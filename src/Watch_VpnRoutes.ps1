# This process can only manage routes for an already running OpenConnect.
# It survives a forced monitor stop so it can clean up when the tunnel exits.
param(
    [Parameter(Mandatory)] [int] $OpenConnectId,
    [Parameter(Mandatory)] [ipaddress] $TunnelAddress
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'lib\vpn_common.ps1')
. (Join-Path $PSScriptRoot 'lib\vpn_routes.ps1')

$repairs = @()
$code = 0
try {
    $client = Get-Process -Id $OpenConnectId
    if ($client.ProcessName -ne 'openconnect') { throw 'OpenConnect process not found.' }
    $address = $TunnelAddress.IPAddressToString
    $binding = @(Get-NetIPAddress -AddressFamily IPv4 -IPAddress $address -AddressState Preferred)
    if ($binding.Count -ne 1) { throw 'VPN address is not unique.' }

    $plan = @(Get-VpnRoutePlan $address $binding[0].InterfaceIndex)
    if ($client.HasExited) { throw 'OpenConnect exited during route selection.' }
    if ($plan.Count) {
        $repairs = @(Install-VpnRouteRepairs $plan)
        Write-Log "Verified temporary VPN routes: $($repairs.Prefix -join ', ')"
        while (-not $client.WaitForExit(30000)) {
            Update-VpnRouteRepairs $repairs $address
        }
    } else {
        Write-Log 'No eligible split route requires repair.'
    }
} catch {
    $code = 1
    Write-Log "Route check failed. Automatic reconnect disabled. $($_.Exception.Message)"
} finally {
    if ($repairs.Count) { Remove-VpnRouteRepairs $repairs }
}
exit $code
