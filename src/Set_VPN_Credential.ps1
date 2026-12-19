# Credential setup is local only. The service is the sole login entry point.
$RootDir = Split-Path -Parent $PSScriptRoot
. (Join-Path $RootDir 'config\config.ps1')

function Save-VpnCredential {
    param(
        [Parameter(Mandatory)] [pscredential] $Credential,
        [Parameter(Mandatory)] [string] $Path
    )

    if ($Credential.UserName -match '[\s"\x00]' -or $Credential.Password.Length -eq 0) {
        throw 'Invalid username or empty password.'
    }
    $Credential | Export-Clixml -LiteralPath $Path -ErrorAction Stop
}

if ($MyInvocation.InvocationName -ne '.') {
    $user = (Read-Host 'Enter VPN username').Trim()
    $password = Read-Host 'Enter VPN password' -AsSecureString
    $path = Get-VpnConfig -ConfigKey 'CredentialFile' -RootDir $RootDir
    Save-VpnCredential -Credential ([pscredential]::new($user, $password)) -Path $path
    Write-Host 'Credential saved locally. No online validation was performed.'
}
