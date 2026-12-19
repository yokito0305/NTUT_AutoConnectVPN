param([switch]$Test, [switch]$Live, [string]$Preview)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$sources = @(Get-ChildItem -LiteralPath $PSScriptRoot -Filter '*.cs' -File | ForEach-Object { $_.FullName })
$options = @('/nologo','/codepage:65001','/optimize+','/warnaserror+','/platform:anycpu',
    '/r:System.Drawing.dll','/r:System.Windows.Forms.dll','/r:System.Management.dll',
    "/win32manifest:$PSScriptRoot\app.manifest")
$temp = Join-Path ([IO.Path]::GetTempPath()) ('AutoVPN-' + [Guid]::NewGuid().ToString('N'))
try {
    if ($Test -or $Live -or $Preview) {
        & $compiler @options /target:exe /main:AutoVPN.TrayTests "/out:$temp.exe" @sources "$root\test\Tray.Tests.cs"
        if ($LASTEXITCODE) { throw 'Test compilation failed.' }
        $mode = if ($Live) { 'live' } else { 'offline' }
        & "$temp.exe" $root $mode $Preview
        if ($LASTEXITCODE) { throw 'Tray test failed.' }
    } else {
        & $compiler @options /target:exe /main:AutoVPN.IconBuilder "/out:$temp.exe" @sources "$PSScriptRoot\tools\IconBuilder.cs"
        if ($LASTEXITCODE) { throw 'Icon compiler failed.' }
        & "$temp.exe" "$temp.ico"
        if ($LASTEXITCODE) { throw 'Icon creation failed.' }
        & $compiler @options /target:winexe "/win32icon:$temp.ico" "/out:$root\AutoVPN.exe" @sources
        if ($LASTEXITCODE) { throw 'AutoVPN build failed.' }
        Get-Item -LiteralPath "$root\AutoVPN.exe"
    }
} finally {
    foreach ($path in "$temp.exe","$temp.ico") {
        if (Test-Path -LiteralPath $path) { Remove-Item -LiteralPath $path }
    }
}
