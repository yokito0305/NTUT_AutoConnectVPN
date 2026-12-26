# Dedicated offline test for the portable package. Run from ordinary Windows PowerShell.
$ErrorActionPreference = 'Stop'
$tray = Join-Path (Split-Path -Parent $PSScriptRoot) 'tray'
$tag = [Guid]::NewGuid().ToString('N')
$temp = [IO.Path]::GetTempPath()
$scratch = Join-Path $temp "AutoVPN-test-$tag"
$bundle = Join-Path $scratch 'portable copy'
$exe = Join-Path $bundle 'AutoVPN.exe'
$docs = Join-Path $bundle 'docs'
$outside = Join-Path $scratch 'extra'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$identity = [Security.Principal.WindowsIdentity]::GetCurrent()
if ([Security.Principal.WindowsPrincipal]::new($identity).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw 'Run the portable test as an ordinary user.'
}
[void](New-Item -Path $scratch -ItemType Directory)
$packageFiles = @()
try {
    $built = & "$tray\build.ps1" -PortableDirectory $bundle
    if ($built.FullName -ne $exe) { throw 'Unexpected build destination.' }
    # Inspect the build without running its entry point.
    $assembly = [Reflection.Assembly]::ReflectionOnlyLoad([IO.File]::ReadAllBytes($exe))
    $target = $assembly.GetCustomAttributesData() | Where-Object {
        $_.AttributeType.FullName -eq 'System.Runtime.Versioning.TargetFrameworkAttribute'
    }
    if (!$target -or $target.ConstructorArguments[0].Value -ne '.NETFramework,Version=v4.8') {
        throw 'Portable AutoVPN.exe must target .NET Framework 4.8 for Windows TLS defaults.'
    }
    foreach ($kind in 'Runtime','Package') {
        $reader = [IO.StreamReader]::new($assembly.GetManifestResourceStream("AutoVPN.$kind"))
        try { $text = $reader.ReadToEnd() } finally { $reader.Dispose() }
        [IO.File]::WriteAllText("$scratch\$kind", $text)
    }
    $packageFiles = @(Get-ChildItem -LiteralPath $bundle -Recurse -Force -File)
    $entries = @($text.Trim().Split([char]10))
    if ($packageFiles.Count -ne ($entries.Count + 1)) { throw 'Extra files in staged package.' }
    $seen = @{}
    foreach ($row in $entries) {
        $sha, $name = $row.Trim().Split([char]124)
        if ($seen.ContainsKey($name) -or $name -match '(\.\.|:|^\\|/|\.ini$|\.xml$|\.log$|\.pid$|\.state|\.lease|\.git)') {
            throw "Unsafe or duplicate package item: $name"
        }
        $seen[$name] = $true
        $path = Join-Path $bundle $name
        if ((Get-FileHash -Algorithm SHA256 -LiteralPath $path).Hash -ne $sha) { throw "Digest mismatch: $name" }
    }
    foreach ($required in 'bin\openconnect.exe','Remove_AutoVPN.bat','src\Prepare_Removal.ps1','config\config.ps1') {
        if (!$seen[$required]) { throw "Missing: $required" }
    }
    Write-Output "Verified $($entries.Count) package items plus the executable."

    # Replace only this temporary EXE with an inert main. Keep the staged resources.
    [IO.File]::Move($exe, "$scratch\compiled.exe")
    $sources = Get-ChildItem -LiteralPath $tray -File -Filter '*.cs' |
        Where-Object { $_.Name -notin 'Program.cs','RemovalDialog.cs' } | ForEach-Object { $_.FullName }
    $options = @('/nologo','/codepage:65001','/warnaserror+','/target:exe','/main:AutoVPN.PortableProbe',
        '/r:System.Drawing.dll','/r:System.Windows.Forms.dll','/r:System.Management.dll',
        '/r:System.Net.Http.dll','/r:System.Runtime.Serialization.dll',
        "/resource:$scratch\Package,AutoVPN.Package","/resource:$scratch\Runtime,AutoVPN.Runtime","/out:$exe")
    & $compiler @options @sources "$PSScriptRoot\PortableProbe.cs"
    if ($LASTEXITCODE) { throw 'Probe compilation failed.' }

    # The content still matches, but both links escape the package's ownership.
    [IO.Directory]::Move($docs, $outside)
    [void](New-Item -ItemType Junction -Path $docs -Target $outside)
    [void](New-Item -ItemType HardLink -Path "$scratch\backup" -Target "$bundle\LICENSE")
    [IO.File]::WriteAllText("$bundle\personal.txt", 'keep me')
    & $exe $tag
    if ($LASTEXITCODE) { throw "Offline removal probe failed ($LASTEXITCODE)." }
    $deadline = [datetime]::UtcNow.AddSeconds(15)
    while ((Test-Path -LiteralPath $exe) -and [datetime]::UtcNow -lt $deadline) { Start-Sleep -Milliseconds 100 }
    if (Test-Path -LiteralPath $exe) { throw 'Test EXE left behind.' }
    if (!(Test-Path -LiteralPath "$outside\autovpn-tray.png") -or !(Test-Path -LiteralPath "$bundle\LICENSE") -or
        [IO.File]::ReadAllText("$bundle\personal.txt") -ne 'keep me' -or
        @(Get-ChildItem -LiteralPath $bundle -Force).Count -ne 3) { throw 'Unexpected leftovers or missing protected files.' }
    Write-Output 'Passed cancellation, self-removal after process exit, junction, hard link and personal file protection.'
} finally {
    # Never recurse into the junction. Only remove this probe's own test paths.
    if ([IO.Directory]::Exists($docs) -and ([IO.File]::GetAttributes($docs) -band [IO.FileAttributes]::ReparsePoint)) {
        [IO.Directory]::Delete($docs)
    }
    foreach ($file in $packageFiles) {
        if (!$file.FullName.StartsWith($bundle + '\')) { throw 'Test boundary failed.' }
        if (Test-Path -LiteralPath $file.FullName) { Remove-Item -LiteralPath $file.FullName }
    }
    foreach ($file in "$bundle\personal.txt","$outside\autovpn-tray.png","$outside\removal-design.md","$scratch\backup",
        "$scratch\compiled.exe","$scratch\Package","$scratch\Runtime") {
        if (Test-Path -LiteralPath $file) { Remove-Item -LiteralPath $file }
    }
    foreach ($path in "$bundle\src\lib","$bundle\src","$bundle\bin","$bundle\config",$docs,$outside,$bundle,$scratch) {
        if ([IO.Directory]::Exists($path)) { [IO.Directory]::Delete($path) }
    }
}
