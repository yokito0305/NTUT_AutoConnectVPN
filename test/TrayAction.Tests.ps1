# Exercise an isolated copy with fake processes, local test data and no VPN scripts.
Describe 'Explicit tray actions' {
    BeforeEach {
        $fixture = Join-Path $TestDrive 'fixture'
        $src = Join-Path $fixture 'src'
        $entry = Join-Path $src 'Invoke_TrayAction.ps1'
        $savedLog = $env:LOGFILE
        New-Item -Path "$src\lib","$fixture\config" -ItemType Directory -Force | Out-Null
        Copy-Item -LiteralPath "$PSScriptRoot\..\src\Invoke_TrayAction.ps1" -Destination $entry
        Set-Content -LiteralPath "$fixture\PidFile" -Value '111'
        Set-Content -LiteralPath "$src\lib\vpn_common.ps1" -Value 'function Write-Log($Message) {}'
        Set-Content -LiteralPath "$src\lib\vpn_cleanup.ps1" -Value @'
function Wait-VpnRouteCleanup($StatePath) {
    $events.Add('cleanup')
    if ($cleanupFailed) { throw 'cleanup timeout' }
}
'@
        Set-Content -LiteralPath "$src\Watch_VpnRoutes.ps1" -Value @'
param($OpenConnectId,$TunnelAddress)
$events.Add("repair $OpenConnectId $TunnelAddress")
exit 0
'@
        Set-Content -LiteralPath "$fixture\config\config.ps1" -Value @'
function Get-VpnConfig($RootDir,$ConfigKey) { Join-Path $RootDir $ConfigKey }
function Import-Clixml($LiteralPath, $ErrorAction) {
    if ($invalidCredential) { throw 'Unable to decrypt' }
    [pscredential]::new('dummy', (ConvertTo-SecureString 'fake' -AsPlainText -Force))
}
function Get-Process($Id,$Name,$ErrorAction) {
    if ($Name -eq "openconnect") { return }
    $fake = [pscustomobject]@{
        ProcessName = if ($Id -eq 111) { "powershell" } else { "openconnect" }
        HasExited = $false
        StartTime = [DateTime]::Today.AddSeconds($Id)
    }
    $fake | Add-Member ScriptMethod Kill { $events.Add("stop " + $this.ProcessName); $this.HasExited = $true }
    $fake | Add-Member ScriptMethod WaitForExit { return $this.HasExited }
    return $fake
}
function Get-CimInstance($ClassName,$Filter) {
    [pscustomobject]@{ CommandLine = "$RootDir\src\AutoVPN_Service.ps1"; ParentProcessId = $fakeParent }
}
function Start-Sleep($Seconds) {}
function Start-Process($FilePath,$ArgumentList,$WindowStyle) {
    if ($ArgumentList -notcontains '-TrayMode') { throw 'Missing tray flag' }
    if ($ArgumentList[-2] -ne '-Transport') { throw 'Missing mode' }
    $events.Add('start ' + $ArgumentList[-1])
}
function Get-NetRoute($AddressFamily,$PolicyStore) {
    [pscustomobject]@{ InterfaceIndex = 9; Protocol = 'NetMgmt'; NextHop = '192.0.2.1'; DestinationPrefix = '10.0.0.0/8' }
}
function Get-NetIPAddress($AddressFamily,$AddressState) {
    [pscustomobject]@{ InterfaceIndex = 9; IPAddress = '192.0.2.1' }
}
'@
        $events = [Collections.Generic.List[string]]::new()
        $fakeParent = 111
        $cleanupFailed = $false
        $invalidCredential = $false
    }

    AfterEach { $env:LOGFILE = $savedLog }

    It 'stops only the verified pair in order' {
        & $entry Disconnect 111 222
        ($events -join ',') | Should Be 'stop powershell,stop openconnect,cleanup'
        Test-Path "$fixture\PidFile" | Should Be $false
    }

    It 'issues one start for a confirmed reconnect' {
        & $entry Reconnect 111 222
        ($events -join ',') | Should Be 'stop powershell,stop openconnect,cleanup,start EspPreferred'
    }

    It 'passes HTTPS only to the new monitor after cleanup' {
        & $entry Reconnect 111 222 -Transport HttpsOnly
        ($events -join ',') | Should Be 'stop powershell,stop openconnect,cleanup,start HttpsOnly'
    }

    It 'rejects an unsupported mode before touching the current session' {
        { & $entry Reconnect 111 222 -Transport 'HttpsOnly --bad' } | Should Throw
        $events.Count | Should Be 0
    }

    It 'preserves the existing session when the current user cannot read the credential' {
        $invalidCredential = $true
        & $entry Reconnect 111 222
        $LASTEXITCODE | Should Be 1
        $events.Count | Should Be 0
        Test-Path "$fixture\PidFile" | Should Be $true
    }

    It 'cancels the new login if the previous cleanup timed out' {
        $cleanupFailed = $true
        & $entry Reconnect 111 222
        $LASTEXITCODE | Should Be 1
        ($events -join ',') | Should Be 'stop powershell,stop openconnect,cleanup'
    }

    It 'leaves an unrelated client alone' {
        $fakeParent = 999
        & $entry Reconnect 111 222
        $events.Count | Should Be 0
        Test-Path "$fixture\PidFile" | Should Be $true
    }

    It 'does not stop or start a tunnel on repair' {
        & $entry Repair 111 222
        ($events -join ',') | Should Be 'repair 222 192.0.2.1'
    }
}
