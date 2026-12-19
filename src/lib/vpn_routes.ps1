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
    param([string] $Address)
    # Find-NetRoute consults Windows locally. It sends no probe to the address.
    $route = Find-NetRoute -RemoteIPAddress $Address -ErrorAction Stop |
        Where-Object { $_.DestinationPrefix }
    if (-not $route -or @($route).Count -ne 1) { throw 'Cannot determine a unique IPv4 route.' }
    return $route
}

function Get-VpnRoutePlan {
    param([string] $TunnelAddress, [int] $InterfaceIndex)

    $routes = @(Get-NetRoute -PolicyStore ActiveStore -AddressFamily IPv4 -ErrorAction Stop)
    # The bundled vpnc-script-win.js uses the tunnel's own address as next hop.
    $split = $routes | Where-Object {
        $_.InterfaceIndex -eq $InterfaceIndex -and $_.NextHop -eq $TunnelAddress -and
        $_.Protocol -eq 'NetMgmt'
    }
    foreach ($route in $split) {
        $prefix = $route.DestinationPrefix
        foreach ($half in Get-VpnRouteHalves $prefix) {
            $best = Get-VpnBestRoute $half.Sample
            if ($best.InterfaceIndex -eq $InterfaceIndex) { continue }
            # Preserve any equally specific or more specific policy on another adapter.
            if ([int]$best.DestinationPrefix.Split('/')[1] -ge [int]$prefix.Split('/')[1]) { continue }
            if ($routes.DestinationPrefix -contains $half.Prefix) { throw "Route conflict for $($half.Prefix)" }
            [pscustomobject]@{
                Parent = $prefix
                Prefix = $half.Prefix
                Sample = $half.Sample
                InterfaceIndex = $InterfaceIndex
            }
        }
    }
}

function Remove-VpnRouteRepairs {
    param([object[]] $Repairs)
    foreach ($repair in $Repairs) {
        try {
            $owned = Get-VpnOwnedRoute $repair
            if ($owned) { Remove-NetRoute -InputObject $owned -Confirm:$false -ErrorAction Stop }
        } catch {
            Write-Log "Route cleanup failed for $($repair.Prefix). Lease will expire."
        }
    }
}

function Get-VpnOwnedRoute {
    param($Repair)
    # Never update or remove a replacement route with a different metric/lifetime.
    Get-NetRoute -InterfaceIndex $Repair.InterfaceIndex -AddressFamily IPv4 -PolicyStore ActiveStore -ErrorAction Stop |
        Where-Object {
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
            $best = Get-VpnBestRoute $item.Sample
            if ($best.InterfaceIndex -ne $item.InterfaceIndex -or $best.NextHop -ne '0.0.0.0' -or
                $best.DestinationPrefix -ne $item.Prefix) {
                throw "Windows did not select the on-link route for $($item.Prefix)"
            }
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
