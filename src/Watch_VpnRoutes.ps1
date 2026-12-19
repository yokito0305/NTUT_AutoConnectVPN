# This process can only manage routes for an already running OpenConnect.
# It survives a forced monitor stop so it can clean up when the tunnel exits.
param(
    [Parameter(Mandatory)] [int] $OpenConnectId,
    [Parameter(Mandatory)] [ipaddress] $TunnelAddress,
    [long] $ClientTicks = 0,
    [string] $ExistingRoutes = ''
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'lib\vpn_common.ps1')
. (Join-Path $PSScriptRoot 'lib\vpn_routes.ps1')
. (Join-Path $PSScriptRoot 'lib\vpn_cleanup.ps1')

$repairs = @()
$statePath = Join-Path (Split-Path -Parent $PSScriptRoot) 'vpn_routes.state'
$recorded = $false
$lock = $null
$code = 0
try {
    # Manual repair has no pre-login baseline. It can own only its new leases.
    $kind = if ($ClientTicks) { 'Routes' } else { 'Repair' }
    $lock = Enter-VpnCleanupLock $kind
    $client = Get-Process -Id $OpenConnectId
    if ($client.ProcessName -ne 'openconnect') { throw 'OpenConnect process not found.' }
    if ($ClientTicks -and $client.StartTime.ToUniversalTime().Ticks -ne $ClientTicks) {
        throw 'OpenConnect process changed.'
    }
    $address = $TunnelAddress.IPAddressToString
    $snapshot = Wait-VpnRouteSnapshot -Client $client -TunnelAddress $address
    if ($ClientTicks) {
        $recorded = Save-VpnSessionRoutes -StatePath $statePath -Snapshot $snapshot -Address $address -ExistingRoutes ($ExistingRoutes -split ',')
    }
    $plan = @(Get-VpnRoutePlan -Snapshot $snapshot)
    if ($client.HasExited) { throw 'OpenConnect exited during route selection.' }
    # Bind subsequent tray checks to this adapter and every expected network.
    # The session's assigned address does not need to be stored in the log.
    $networks = $snapshot.Candidates.Parent | Sort-Object -Unique
    Write-Log "VPN route scope: $($snapshot.Candidates[0].InterfaceIndex) $($networks -join ',')"
    if ($plan.Count) {
        $repairs = @(Install-VpnRouteRepairs $plan)
    }
    # A normal NTUT connection needs no corrective action. The tray verifies
    # both paths independently, including any pre-existing on-link child.
    $defaults = @($snapshot.Candidates | Where-Object { $_.CampusDefault })
    $corrective = @($plan | Where-Object { -not $_.CampusDefault -or -not $ClientTicks })
    if ($defaults.Count) {
        Write-Log "Verified default VPN routes: $($defaults.Prefix -join ', ')"
    }
    if ($corrective.Count) {
        Write-Log "Verified temporary VPN routes: $($corrective.Prefix -join ', ')"
    } else {
        Write-Log 'No eligible split route requires repair.'
    }
    if ($repairs.Count) {
        while (-not $client.WaitForExit(30000)) {
            Update-VpnRouteRepairs $repairs $address
        }
    }
} catch {
    $code = 1
    Write-Log "Route check failed. Automatic reconnect disabled. $($_.Exception.Message)"
} finally {
    try {
        # A healthy /16 still needs cleanup, even when no /17 was installed.
        if ($recorded -and -not $client.HasExited) { $client.WaitForExit() }
        if ($repairs.Count) {
            try { Remove-VpnRouteRepairs $repairs -Strict }
            catch {
                $code = 1
                $marker = [IO.File]::Open("$statePath.lease", 'CreateNew', 'Write', 'None')
                $marker.Dispose()
                Write-Log 'Temporary route cleanup failed. Reconnect disabled until leases expire.'
            }
        }
        if ($recorded -and $client.HasExited) { Clear-VpnSessionRoutes -StatePath $statePath }
    } catch {
        $code = 1
        Write-Log 'Route cleanup failed. Automatic reconnect disabled.'
    } finally { Exit-VpnCleanupLock $lock }
}
exit $code
