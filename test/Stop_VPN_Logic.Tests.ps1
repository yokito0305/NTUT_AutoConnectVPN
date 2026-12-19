$repoRoot = Split-Path -Parent $PSScriptRoot
$libPath = Join-Path $repoRoot 'src/lib/vpn_common.ps1'
$scriptPath = Join-Path $repoRoot 'src/Stop_VPN_Logic.ps1'
. $libPath
. $scriptPath

Describe 'Invoke-StopVpnLogic' {
    It 'logs missing PID files gracefully' {
        $pidPath = Join-Path $TestDrive 'vpn_service.pid'
        $logPath = Join-Path $TestDrive 'vpn_history.log'
        Mock -CommandName Get-Process -MockWith { @() }

        Invoke-StopVpnLogic -PidPath $pidPath -LogPath $logPath

        $logContent = Get-Content -Path $logPath -Raw
        $logContent | Should Match 'PID file not found'
    }

    BeforeEach {
        $events = [Collections.Generic.List[string]]::new()
        $wrongService = $false
        Mock Wait-VpnRouteCleanup { $events.Add('cleanup') }
        Mock Get-Process {
            $proc = [pscustomobject]@{
                ProcessName = if ($Id -eq 1234) { 'powershell' } else { 'openconnect' }
                HasExited = $false
                StartTime = [datetime]::Today.AddSeconds([int]$Id[0])
            }
            $proc | Add-Member ScriptMethod Kill { $events.Add($this.ProcessName); $this.HasExited = $true }
            $proc | Add-Member ScriptMethod WaitForExit { return $this.HasExited }
            $proc
        }
        Mock Get-CimInstance {
            if ($Filter -like 'ParentProcessId=*') { return [pscustomobject]@{ ProcessId = 2345 } }
            $command = if ($wrongService) { 'foreign.ps1' } else { Join-Path $ScriptRoot 'AutoVPN_Service.ps1' }
            [pscustomobject]@{ CommandLine = $command }
        }
    }

    It 'stops the monitored pair then waits for cleanup' {
        $pidPath = Join-Path $TestDrive 'vpn_service.pid'
        $logPath = Join-Path $TestDrive 'vpn_history.log'
        Set-Content -Path $pidPath -Value 1234

        Invoke-StopVpnLogic -PidPath $pidPath -LogPath $logPath

        ($events -join ',') | Should Be 'powershell,openconnect,cleanup'
        Test-Path $pidPath | Should Be $false
    }

    It 'does not stop a foreign service or its tunnel when a PID is stale' {
        $wrongService = $true
        $pidPath = Join-Path $TestDrive 'foreign.pid'
        Set-Content -LiteralPath $pidPath -Value 1234
        { Invoke-StopVpnLogic -PidPath $pidPath -LogPath (Join-Path $TestDrive 'stop.log') } | Should Throw
        $events.Count | Should Be 0
        Test-Path $pidPath | Should Be $true
    }
}
