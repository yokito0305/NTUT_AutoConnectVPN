# Build from a fixed list. A development build has no uninstallable package resource.
param(
    [Parameter(Mandatory)] [string] $Source,
    [Parameter(Mandatory)] [string] $Destination,
    [Parameter(Mandatory)] [string[]] $Runtime,
    [Parameter(Mandatory)] [string] $Manifest
)
$ErrorActionPreference = 'Stop'
$bundle = $Runtime + @(
    'LICENSE','README.md','Check_VPN.bat','Start_VPN.bat','Stop_VPN.bat',
    'Set_VPN_Credential.bat','Remove_AutoVPN.bat','docs\autovpn-tray.png','docs\removal-design.md',
    'config\README.md','config\QUICKREF.md','src\Check_VPN_Status.ps1',
    'src\Set_VPN_Credential.ps1','src\Stop_VPN_Logic.ps1'
)
$bundle += @('COPYING','iconv.dll','libffi-6.dll','libgcc_s_seh-1.dll','libgmp-10.dll',
    'libgnutls-30.dll','libhogweed-5.dll','libnettle-7.dll','libopenconnect-5.dll',
    'libp11-kit-0.dll','libssp-0.dll','libtasn1-6.dll','libwinpthread-1.dll','libxml2-2.dll',
    'openconnect.exe','version','vpnc-script-win.js','wintun.dll','zlib1.dll') |
    ForEach-Object { 'bin\' + $_ }

foreach ($name in $bundle) {
    $path = Join-Path $Source $name
    if (!(Test-Path -LiteralPath $path -PathType Leaf) -or
        ((Get-Item -LiteralPath $path -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw "Missing or linked release input: $name"
    }
}
if (Test-Path -LiteralPath $Destination) { throw 'Select a new directory for the portable build.' }
$target = (New-Item -Path $Destination -ItemType Directory).FullName
$entries = foreach ($name in $bundle) {
    $file = Join-Path $target $name
    [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($file))
    [IO.File]::Copy((Join-Path $Source $name), $file, $false)
    (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash + '|' + $name
}
$entries | Set-Content -LiteralPath $Manifest -Encoding UTF8
return $target
