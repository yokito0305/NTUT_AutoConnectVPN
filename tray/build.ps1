param([switch]$Test, [switch]$Live, [string]$Preview, [switch]$TestElevation, [string]$OutputPath,
    [string]$PortableDirectory)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
if ($PortableDirectory -and ($OutputPath -or $Test -or $Live -or $Preview -or $TestElevation)) {
    throw 'Use -PortableDirectory on its own.'
}
if (!$OutputPath) { $OutputPath = Join-Path $root 'AutoVPN.exe' }
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$sources = @(Get-ChildItem -LiteralPath $PSScriptRoot -Filter '*.cs' -File | ForEach-Object { $_.FullName })
$options = @('/nologo','/codepage:65001','/optimize+','/warnaserror+','/platform:anycpu',
    '/r:System.Drawing.dll','/r:System.Windows.Forms.dll','/r:System.Management.dll',
    '/r:System.Net.Http.dll','/r:System.Runtime.Serialization.dll',
    "/win32manifest:$PSScriptRoot\app.manifest")
$temp = Join-Path ([IO.Path]::GetTempPath()) ('AutoVPN-' + [Guid]::NewGuid().ToString('N'))
try {
    # Bind this executable to the scripts and portable runtime it will run as administrator.
    # No digest list is accepted from the tray at run time.
    $files = @('config\config.ps1', 'src\AutoVPN_Service.ps1', 'src\Invoke_TrayAction.ps1', 'src\Prepare_Removal.ps1',
        'src\Watch_VpnRoutes.ps1', 'src\lib\vpn_common.ps1', 'src\lib\vpn_cleanup.ps1', 'src\lib\vpn_routes.ps1')
    if ($PortableDirectory) {
        # Never infer ownership from a working directory. Stage only reviewed release inputs.
        $root = (& "$PSScriptRoot\Stage-Portable.ps1" -Source $root -Destination $PortableDirectory -Runtime $files -Manifest "$temp.package")
        $OutputPath = Join-Path $root 'AutoVPN.exe'
        $options += "/resource:$temp.package,AutoVPN.Package"
    }
    if (Test-Path -LiteralPath "$root\bin") {
        $files += @(Get-ChildItem -LiteralPath "$root\bin" -File -Force |
            Where-Object { $_.Name -eq 'openconnect.exe' -or $_.Extension -in '.dll','.js' } |
            ForEach-Object { 'bin\' + $_.Name })
    }
    $files | ForEach-Object {
        $hash = Get-FileHash -LiteralPath (Join-Path $root $_) -Algorithm SHA256
        if (-not $hash.Hash) { throw "Could not hash $_" }
        $hash.Hash + '|' + $_
    } | Set-Content -LiteralPath "$temp.files" -Encoding UTF8
    $options += "/resource:$temp.files,AutoVPN.Runtime"
    if ($TestElevation) {
        if ($Test -or $Live -or $Preview) { throw 'Use -TestElevation on its own.' }
        # The probe has a separate entry point. It can only decline synthetic requests.
        & $compiler @options /target:exe /main:AutoVPN.UacProbe "/out:$temp.exe" @sources "$root\test\UacProbe.cs"
        if ($LASTEXITCODE) { throw 'UAC probe compilation failed.' }
        & "$temp.exe"
        if ($LASTEXITCODE) { throw 'UAC probe cancelled or failed.' }
    } elseif ($Test -or $Live -or $Preview) {
        & $compiler @options /target:exe /main:AutoVPN.TrayTests "/out:$temp.exe" @sources "$root\test\Tray.Tests.cs" "$root\test\Admin.Tests.cs" "$root\test\Removal.Tests.cs" "$root\test\Transport.Tests.cs" "$root\test\TrayMenu.Tests.cs"
        if ($LASTEXITCODE) { throw 'Test compilation failed.' }
        $mode = if ($Live) { 'live' } else { 'offline' }
        & "$temp.exe" $root $mode $Preview
        if ($LASTEXITCODE) { throw 'Tray test failed.' }
    } else {
        & $compiler @options /target:exe /main:AutoVPN.IconBuilder "/out:$temp.exe" @sources "$PSScriptRoot\tools\IconBuilder.cs"
        if ($LASTEXITCODE) { throw 'Icon compiler failed.' }
        & "$temp.exe" "$temp.ico"
        if ($LASTEXITCODE) { throw 'Icon creation failed.' }
        & $compiler @options /target:winexe "/win32icon:$temp.ico" "/out:$OutputPath" @sources
        if ($LASTEXITCODE) { throw 'AutoVPN build failed.' }
        Get-Item -LiteralPath $OutputPath
    }
} finally {
    foreach ($path in "$temp.exe","$temp.ico","$temp.files","$temp.package") {
        if (Test-Path -LiteralPath $path) { Remove-Item -LiteralPath $path }
    }
}
