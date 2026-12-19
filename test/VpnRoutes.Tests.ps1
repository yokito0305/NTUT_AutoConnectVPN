. (Join-Path $PSScriptRoot '..\src\lib\vpn_routes.ps1')

Describe 'Windows split route repair' {
    # Shadow network cmdlets so even an unmatched mock cannot change the host.
    function Get-NetRoute { param($InterfaceIndex, $PolicyStore, $AddressFamily) $script:fakeRoutes }
    function New-NetRoute { param($DestinationPrefix, $InterfaceIndex, $NextHop, $RouteMetric, $PolicyStore, $ValidLifetime, $PreferredLifetime) throw 'Unexpected route creation' }
    function Remove-NetRoute { param($InputObject, $Confirm) throw 'Unexpected route removal' }
    function Find-NetRoute {
        param($RemoteIPAddress)
        if ($script:overrides.ContainsKey($RemoteIPAddress)) { return $script:overrides[$RemoteIPAddress] }
        [pscustomobject]@{ InterfaceIndex = 5; DestinationPrefix = '0.0.0.0/0' }
    }

    BeforeEach {
        $script:fakeRoutes = @([pscustomobject]@{
            DestinationPrefix = '198.51.100.0/24'
            NextHop = '192.0.2.9'
            InterfaceIndex = 42
            Protocol = 'NetMgmt'
        })
        $script:overrides = @{}
    }

    It 'splits a misrouted network into two exact halves' {
        $plan = @(Get-VpnRoutePlan '192.0.2.9' 42)
        $plan.Count | Should Be 2
        $plan[0].Prefix | Should Be '198.51.100.0/25'
        $plan[1].Prefix | Should Be '198.51.100.128/25'
        $plan[1].InterfaceIndex | Should Be 42
    }

    It 'supports prefixes between octet boundaries' {
        $halves = @(Get-VpnRouteHalves '10.88.0.0/13')
        $halves[1].Prefix | Should Be '10.92.0.0/14'
    }

    It 'excludes defaults, broad tunnels, multicast and host routes' {
        foreach ($prefix in '0.0.0.0/0','128.0.0.0/1','224.0.0.0/8','198.51.100.15/32') {
            @(Get-VpnRouteHalves $prefix).Count | Should Be 0
        }
    }

    It 'skips healthy routes' {
        $script:overrides['198.51.100.1'] = $script:fakeRoutes[0]
        $script:overrides['198.51.100.129'] = $script:fakeRoutes[0]
        @(Get-VpnRoutePlan '192.0.2.9' 42).Count | Should Be 0
    }

    It 'ignores other adapters and other next hops' {
        @(Get-VpnRoutePlan '192.0.2.9' 43).Count | Should Be 0
        @(Get-VpnRoutePlan '192.0.2.8' 42).Count | Should Be 0
    }

    It 'preserves more specific exceptions' {
        $script:overrides['198.51.100.1'] = [pscustomobject]@{ InterfaceIndex=5; DestinationPrefix='198.51.100.1/32' }
        $plan = @(Get-VpnRoutePlan '192.0.2.9' 42)
        $plan.Count | Should Be 1
        $plan[0].Prefix | Should Be '198.51.100.128/25'
    }

    It 'fails closed on an existing child route' {
        $script:fakeRoutes += [pscustomobject]@{ DestinationPrefix='198.51.100.0/25'; InterfaceIndex=3 }
        { Get-VpnRoutePlan '192.0.2.9' 42 } | Should Throw
    }

    It 'rolls back only the new temporary route if verification fails' {
        $plan = @(Get-VpnRoutePlan '192.0.2.9' 42)
        Mock New-NetRoute { [pscustomobject]@{ RouteMetric = 7 } }
        $script:fakeRoutes += [pscustomobject]@{
            DestinationPrefix=$plan[0].Prefix; RouteMetric=7; NextHop='0.0.0.0'
            ValidLifetime=[timespan]::FromSeconds(89)
        }
        Mock Remove-NetRoute {}
        { Install-VpnRouteRepairs $plan } | Should Throw
        Assert-MockCalled New-NetRoute -Exactly -Times 1 -Scope It -ParameterFilter {
            $PolicyStore -eq 'ActiveStore' -and $NextHop -eq '0.0.0.0' -and $ValidLifetime.TotalSeconds -eq 90
        }
        Assert-MockCalled Remove-NetRoute -Exactly -Times 1 -Scope It -ParameterFilter {
            $InputObject.DestinationPrefix -eq '198.51.100.0/25'
        }
    }

    It 'never removes a permanent replacement route' {
        $repair = [pscustomobject]@{ InterfaceIndex=42; Prefix='198.51.100.0/25'; Metric=7 }
        $script:fakeRoutes = @([pscustomobject]@{
            DestinationPrefix=$repair.Prefix; RouteMetric=7; NextHop='0.0.0.0'
            ValidLifetime=[timespan]::MaxValue
        })
        Mock Remove-NetRoute {}
        Remove-VpnRouteRepairs @($repair)
        Assert-MockCalled Remove-NetRoute -Exactly -Times 0 -Scope It
    }
}
