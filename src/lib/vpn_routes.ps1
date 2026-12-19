# Split a canonical IPv4 prefix by setting the first host bit in its second half.
# More specific routes (including the VPN gateway exception) still take priority.
function Get-VpnRouteHalves {
    param([string] $Prefix)

    $network, $length = $Prefix.Split('/')
    $bits = [int] $length
    if ($bits -lt 8 -or $bits -gt 30) { return }

    $bytes = [ipaddress]::Parse($network).GetAddressBytes()
    if ($bytes.Length -ne 4 -or $bytes[0] -ge 224 -or $bytes[0] -in 0, 127) { return }

    $octet = [int][math]::Floor($bits / 8)
    foreach ($half in 0, 1) {
        $bytes[$octet] = $bytes[$octet] -bor ($half -shl (7 - $bits % 8))
        $base = [ipaddress]::new($bytes)
        $sample = $base.GetAddressBytes()
        if ($bits -lt 30) { $sample[3]++ }
        [pscustomobject]@{
            Prefix = "$($base.IPAddressToString)/$($bits + 1)"
            Sample = [ipaddress]::new($sample).IPAddressToString
        }
    }
}

function Get-VpnBestRoute {
    param([string] $Address, [string] $ExpectedSource)
    # Find-NetRoute consults Windows locally. It sends no probe to the address.
    $selection = @(Find-NetRoute -RemoteIPAddress $Address -ErrorAction Stop)
    $routes = @($selection | Where-Object { $_.DestinationPrefix })
    if ($routes.Count -ne 1) { throw 'Cannot determine a unique IPv4 route.' }
    if ($ExpectedSource) {
        $source = @($selection | Where-Object { $_.IPAddress })
        if ($source.Count -ne 1 -or $source[0].IPAddress -ne $ExpectedSource -or
            $source[0].InterfaceIndex -ne $routes[0].InterfaceIndex) {
            throw 'Windows did not select the current VPN source address.'
        }
    }
    return $routes[0]
}

function Assert-VpnOnLinkRoute {
    param($Item)
    $best = Get-VpnBestRoute -Address $Item.Sample -ExpectedSource $Item.ExpectedSource
    if ($best.InterfaceIndex -ne $Item.InterfaceIndex -or $best.NextHop -ne '0.0.0.0' -or
        $best.DestinationPrefix -ne $Item.Prefix) {
        throw "Windows did not select the on-link route for $($Item.Prefix)"
    }
}

function Get-VpnRouteSnapshot {
    param([string] $TunnelAddress, [int] $InterfaceIndex)

    $routes = @(Get-NetRoute -PolicyStore ActiveStore -AddressFamily IPv4 -ErrorAction Stop)
    # vpnc-script-win.js uses the tunnel address as next hop. An old session's
    # split route can still exist on the same adapter after a quick reconnect.
    $candidates = @(foreach ($route in $routes) {
        if ($route.InterfaceIndex -ne $InterfaceIndex -or $route.NextHop -ne $TunnelAddress -or
            $route.Protocol -ne 'NetMgmt') { continue }
        $campus = $route.DestinationPrefix -eq '140.124.0.0/16'
        foreach ($half in Get-VpnRouteHalves $route.DestinationPrefix) {
            [pscustomobject]@{
                Parent = $route.DestinationPrefix
                Prefix = $half.Prefix
                Sample = $half.Sample
                InterfaceIndex = $InterfaceIndex
                CampusDefault = $campus
                ExpectedSource = if ($campus) { $TunnelAddress }
            }
        }
    })
    [pscustomobject]@{ Routes = $routes; Candidates = $candidates }
}

function Wait-VpnRouteSnapshot {
    param(
        [Parameter(Mandatory)] $Client,
        [Parameter(Mandatory)] [string] $TunnelAddress
    )

    # Poll local state only. WaitForExit interrupts the delay if this client exits.
    $timer = [Diagnostics.Stopwatch]::StartNew()
    $deadlineMs = 15000
    $intervalMs = 500
    $maxChecks = 1 + $deadlineMs / $intervalMs
    $check = 0
    do {
        $check++
        if ($Client.HasExited) { throw 'OpenConnect exited before the VPN interface was ready.' }
        # Filtering locally avoids a terminating CIM "no matching objects" error
        # while Windows is assigning the address or checking it for duplicates.
        $bindings = @(Get-NetIPAddress -AddressFamily IPv4 -PolicyStore ActiveStore -ErrorAction Stop |
            Where-Object { $_.IPAddress -eq $TunnelAddress })
        if ($Client.HasExited) { throw 'OpenConnect exited during VPN interface setup.' }
        if ($bindings.Count -gt 1) { throw 'VPN address is not unique.' }
        $state = if ($bindings.Count) { [string]$bindings[0].AddressState } else { 'not present' }
        if ($state -eq 'Duplicate') { throw 'Windows detected a duplicate VPN address.' }
        $reason = "IPv4 address state: $state"
        if ($state -eq 'Preferred') {
            $reason = 'address query exceeded the deadline'
            if ($timer.ElapsedMilliseconds -ge $deadlineMs) { break }
            $snapshot = Get-VpnRouteSnapshot $TunnelAddress $bindings[0].InterfaceIndex
            if ($Client.HasExited) { throw 'OpenConnect exited during VPN interface setup.' }
            $reason = 'route query exceeded the deadline'
            if ($timer.ElapsedMilliseconds -ge $deadlineMs) { break }
            if ($snapshot.Candidates.Count) { return $snapshot }
            $reason = 'no matching IPv4 split route on the VPN interface'
        }
        if ($check -eq 1) { Write-Log "Waiting for VPN network configuration: $reason." }
        $remaining = $deadlineMs - $timer.ElapsedMilliseconds
        if ($remaining -le 0 -or $check -ge $maxChecks) { break }
        if ($Client.WaitForExit([int][math]::Min([long]$intervalMs, $remaining))) {
            throw 'OpenConnect exited while waiting for VPN network configuration.'
        }
    } while ($timer.ElapsedMilliseconds -lt $deadlineMs)
    throw "VPN network configuration timed out after $check checks ($reason)."
}

function Get-VpnRoutePlan {
    param([Parameter(Mandatory)] $Snapshot)

    # The two campus halves are the default even when Windows selects a
    # self-hop on the correct adapter. Never adopt or replace another lease.
    $campus = @($Snapshot.Candidates | Where-Object { $_.CampusDefault })
    if ($campus.Count) {
        if ($campus.Count -ne 2) { throw 'Ambiguous NTUT split route.' }
        $parent = $campus[0].Parent
        $competing = $Snapshot.Routes | Where-Object {
            $_.DestinationPrefix -eq $parent -and $_.InterfaceIndex -ne $campus[0].InterfaceIndex
        }
        $permanent = Get-NetRoute -PolicyStore PersistentStore -ErrorAction Stop | Where-Object {
            $_.DestinationPrefix -eq $parent -or $_.DestinationPrefix -in $campus.Prefix
        }
        if ($competing -or $permanent) { throw 'Conflicting or persistent NTUT route. No routes changed.' }
    }
    foreach ($item in $Snapshot.Candidates) {
        if ($item.CampusDefault) {
            $existing = @($Snapshot.Routes | Where-Object { $_.DestinationPrefix -eq $item.Prefix })
            if (-not $existing.Count) { $item; continue }
            if ($existing.Count -ne 1 -or $existing[0].InterfaceIndex -ne $item.InterfaceIndex -or
                $existing[0].NextHop -ne '0.0.0.0') { throw "Route conflict for $($item.Prefix)" }
            Assert-VpnOnLinkRoute $item
            continue
        }
        # Other networks retain the original repair-on-demand policy.
        $best = Get-VpnBestRoute $item.Sample
        if ($best.InterfaceIndex -eq $item.InterfaceIndex) { continue }
        # Preserve any equally specific or more specific policy on another adapter.
        if ([int]$best.DestinationPrefix.Split('/')[1] -ge [int]$item.Parent.Split('/')[1]) { continue }
        if ($Snapshot.Routes.DestinationPrefix -contains $item.Prefix) {
            throw "Route conflict for $($item.Prefix)"
        }
        $item
    }
}

function Remove-VpnRouteRepairs {
    param([object[]] $Repairs, [switch] $Strict)
    $failed = $false
    foreach ($repair in $Repairs) {
        try {
            $owned = @(Get-VpnOwnedRoute $repair)
            if ($owned.Count -gt 1) { throw 'Ambiguous lease.' }
            if ($owned.Count) {
                $permanent = Get-NetRoute -PolicyStore PersistentStore -ErrorAction Stop | Where-Object {
                    $_.InterfaceIndex -eq $repair.InterfaceIndex -and $_.DestinationPrefix -eq $repair.Prefix -and
                    $_.NextHop -eq '0.0.0.0'
                }
                if ($permanent) { throw 'A persistent child route is protected.' }
                Remove-NetRoute -InputObject $owned[0] -Confirm:$false -ErrorAction Stop
                if ($Strict -and (Get-VpnOwnedRoute $repair)) { throw 'Lease still present.' }
            }
        } catch {
            $failed = $true
            Write-Log "Route cleanup failed for $($repair.Prefix). Lease will expire."
        }
    }
    if ($Strict -and $failed) { throw 'Temporary route cleanup failed.' }
}

function Get-VpnOwnedRoute {
    param($Repair)
    # Never update or remove a replacement route with a different metric/lifetime.
    Get-NetRoute -AddressFamily IPv4 -PolicyStore ActiveStore -ErrorAction Stop |
        Where-Object {
            $_.InterfaceIndex -eq $Repair.InterfaceIndex -and
            $_.DestinationPrefix -eq $Repair.Prefix -and $_.NextHop -eq '0.0.0.0' -and
            $_.RouteMetric -eq $Repair.Metric -and $_.ValidLifetime.TotalSeconds -le 90
        }
}

function Install-VpnRouteRepairs {
    param([object[]] $Plan)

    $added = @()
    $lease = [timespan]::FromSeconds(90)
    try {
        foreach ($item in $Plan) {
            $parameters = @{
                DestinationPrefix = $item.Prefix
                InterfaceIndex = $item.InterfaceIndex
                NextHop = '0.0.0.0'
                RouteMetric = 7
                PolicyStore = 'ActiveStore'
                ValidLifetime = $lease
                PreferredLifetime = $lease
            }
            $route = New-NetRoute @parameters -ErrorAction Stop
            $added += [pscustomobject]@{
                InterfaceIndex = $item.InterfaceIndex
                Parent = $item.Parent
                Prefix = $item.Prefix
                Metric = $route.RouteMetric
            }
            Assert-VpnOnLinkRoute $item
        }
        return $added
    } catch {
        Remove-VpnRouteRepairs $added
        throw
    }
}

function Update-VpnRouteRepairs {
    param([object[]] $Repairs, [string] $TunnelAddress)
    $lease = [timespan]::FromSeconds(90)
    foreach ($repair in $Repairs) {
        $index = $repair.InterfaceIndex
        $address = Get-NetIPAddress -InterfaceIndex $index -IPAddress $TunnelAddress -AddressState Preferred -ErrorAction Stop
        $parent = Get-NetRoute -InterfaceIndex $index -DestinationPrefix $repair.Parent -NextHop $TunnelAddress -PolicyStore ActiveStore -ErrorAction Stop
        if (-not $address -or -not $parent) { throw 'VPN binding or split route disappeared.' }
        $owned = Get-VpnOwnedRoute $repair
        if (-not $owned) { throw "Route ownership lost for $($repair.Prefix)" }
        Set-NetRoute -InputObject $owned -ValidLifetime $lease -PreferredLifetime $lease -ErrorAction Stop
    }
}
