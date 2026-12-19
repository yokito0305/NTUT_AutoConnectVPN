# Only the fixed tray request reaches this script. No credential, login or file-removal path.
param(
    [Parameter(Mandatory)] [int] $MonitorId,
    [Parameter(Mandatory)] [int] $OpenConnectId,
    [Parameter(Mandatory)] [long] $MonitorTicks,
    [Parameter(Mandatory)] [long] $ClientTicks
)

$ErrorActionPreference = 'Stop'
$RootDir = Split-Path -Parent $PSScriptRoot
. (Join-Path $RootDir 'config\config.ps1')
. (Join-Path $PSScriptRoot 'lib\vpn_common.ps1')
. (Join-Path $PSScriptRoot 'lib\vpn_routes.ps1')
. (Join-Path $PSScriptRoot 'lib\vpn_cleanup.ps1')

function Confirm-RemovalProcesses {
    $pidPath = Get-VpnConfig -RootDir $RootDir -ConfigKey PidFile
    $service = Join-Path $PSScriptRoot 'AutoVPN_Service.ps1'
    $executable = Get-VpnConfig -RootDir $RootDir -ConfigKey OpenConnectExe
    $monitor = Get-Process -Id $MonitorId -ErrorAction Stop
    $client = Get-Process -Id $OpenConnectId -ErrorAction Stop
    # Keep handles to these exact processes throughout validation and termination.
    if (!$monitor.Handle -or !$client.Handle) { throw 'Process unavailable.' }
    $server = Get-CimInstance -ClassName Win32_Process -Filter "ProcessId=$MonitorId"
    $tunnel = Get-CimInstance -ClassName Win32_Process -Filter "ProcessId=$OpenConnectId"
    $path = [regex]::Escape($service)
    $invocation = '^\s*(?:"[^"]*powershell\.exe"|[^\s"]*powershell\.exe)\s+(?:-NoProfile\s+|-NonInteractive\s+|-ExecutionPolicy\s+Bypass\s+|-WindowStyle\s+Hidden\s+)*-File\s+(?:"' + $path + '"|' + $path + ')(?:\s+-(?:AlreadyElevated|TrayMode))*\s*$'
    # CIM creation times are rounded to microseconds. Compare against the process
    # handles as well as the immutable timestamps from both UI snapshots.
    if (!$server -or !$tunnel -or (Get-Content -LiteralPath $pidPath -Raw).Trim() -ne "$MonitorId" -or
        $monitor.Path -ne "$PSHOME\powershell.exe" -or $server.CommandLine -notmatch $invocation -or
        $client.Path -ne $executable -or $tunnel.ParentProcessId -ne $MonitorId -or
        $monitor.SessionId -ne $client.SessionId -or $monitor.SessionId -ne [Diagnostics.Process]::GetCurrentProcess().SessionId -or
        [math]::Abs($monitor.StartTime.ToUniversalTime().Ticks - $MonitorTicks) -ge 10 -or
        [math]::Abs($client.StartTime.ToUniversalTime().Ticks - $ClientTicks) -ge 10 -or
        $client.StartTime -lt $monitor.StartTime -or $monitor.HasExited -or $client.HasExited) {
        throw 'Session identity changed.'
    }
    return $monitor, $client
}

try {
    $state = Join-Path $RootDir 'vpn_routes.state'
    foreach ($file in @($state, "$state.lease", (Get-VpnConfig -RootDir $RootDir -ConfigKey PidFile))) {
        if ((Test-Path -LiteralPath $file) -and
            ((Get-Item -LiteralPath $file -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            throw 'Unexpected link.'
        }
    }
    $env:LOGFILE = $null
    if ($MonitorId -gt 0 -and $OpenConnectId -gt 0 -and $MonitorTicks -gt 0 -and $ClientTicks -ge $MonitorTicks) {
        $monitor, $client = Confirm-RemovalProcesses
        # Stop the reconnect loop first. The separate route guards must finish normally.
        $monitor.Kill()
        if (!$monitor.WaitForExit(5000)) { throw 'Monitor still running.' }
        if (!$client.HasExited) { $client.Kill() }
        if (!$client.WaitForExit(5000)) { throw 'Client still running.' }
        $pidPath = Get-VpnConfig -RootDir $RootDir -ConfigKey PidFile
        if ((Get-Content -LiteralPath $pidPath -Raw).Trim() -ne "$MonitorId") { throw 'Monitor changed.' }
    } elseif ($MonitorId -ne 0 -or $OpenConnectId -ne 0 -or $MonitorTicks -ne 0 -or $ClientTicks -ne 0) {
        throw 'Invalid session.'
    }
    if (Get-Process -Name openconnect -ErrorAction SilentlyContinue) { throw 'Another tunnel started.' }
    Wait-VpnRouteCleanup -StatePath $state -Recover
    if ((Test-Path -LiteralPath $state) -or (Test-Path -LiteralPath "$state.lease")) { throw 'Cleanup incomplete.' }
    exit 0
} catch {
    # The caller must keep the PID and recovery files on all failures.
    exit 1
}
