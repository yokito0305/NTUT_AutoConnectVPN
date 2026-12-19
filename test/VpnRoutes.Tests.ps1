. (Join-Path $PSScriptRoot '..\src\lib\vpn_routes.ps1')

Describe 'Windows split route repair' {
    # Shadow network cmdlets so even an unmatched mock cannot change the host.
    function Get-NetRoute {
        param($InterfaceIndex, $PolicyStore, $AddressFamily)
        if ($PolicyStore -eq 'PersistentStore') { return $script:permanent }
        $script:fakeRoutes
    }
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
        $script:permanent = @()
    }

    It 'plans both default NTUT halves even when the current /16 already wins' {
        $script:fakeRoutes[0].DestinationPrefix = '140.124.0.0/16'
        $script:overrides['140.124.0.1'] = $script:fakeRoutes[0]
        $script:overrides['140.124.128.1'] = $script:fakeRoutes[0]
        $plan = @(Get-VpnRoutePlan (Get-VpnRouteSnapshot '192.0.2.9' 42))
        ($plan.Prefix -join ',') | Should Be '140.124.0.0/17,140.124.128.0/17'
        ($plan.Sample -join ',') | Should Be '140.124.0.1,140.124.128.1'
        ($plan.ExpectedSource -join ',') | Should Be '192.0.2.9,192.0.2.9'
    }

    It 'plans both halves when an old self-hop wins on the same adapter and preserves the gateway exception' {
        $script:fakeRoutes[0].DestinationPrefix = '140.124.0.0/16'
        $script:fakeRoutes += [pscustomobject]@{ DestinationPrefix='140.124.0.0/16'; InterfaceIndex=42; NextHop='192.0.2.8'; Protocol='NetMgmt' }
        $script:fakeRoutes += [pscustomobject]@{ DestinationPrefix='140.124.4.100/32'; InterfaceIndex=5; NextHop='192.0.2.1'; Protocol='NetMgmt' }
        $script:overrides['140.124.0.1'] = $script:fakeRoutes[1]
        $script:overrides['140.124.128.1'] = $script:fakeRoutes[1]
        $plan = @(Get-VpnRoutePlan (Get-VpnRouteSnapshot '192.0.2.9' 42))
        ($plan.Prefix -join ',') | Should Be '140.124.0.0/17,140.124.128.0/17'
        $script:fakeRoutes.Count | Should Be 3
    }

    It 'requires the NTUT parent to belong to this address on the VPN interface' {
        $script:fakeRoutes[0].DestinationPrefix = '140.124.0.0/16'
        @(Get-VpnRoutePlan (Get-VpnRouteSnapshot '192.0.2.8' 42)).Count | Should Be 0
        @(Get-VpnRoutePlan (Get-VpnRouteSnapshot '192.0.2.9' 43)).Count | Should Be 0
    }

    It 'reuses an already selected direct half without taking ownership' {
        $script:fakeRoutes[0].DestinationPrefix = '140.124.0.0/16'
        $source = [pscustomobject]@{ InterfaceIndex=42; IPAddress='192.0.2.9' }
        $script:fakeRoutes += [pscustomobject]@{ DestinationPrefix='140.124.0.0/17'; InterfaceIndex=42; NextHop='0.0.0.0' }
        $script:overrides['140.124.0.1'] = @($source,$script:fakeRoutes[1])
        $plan = @(Get-VpnRoutePlan (Get-VpnRouteSnapshot '192.0.2.9' 42))
        $plan.Count | Should Be 1
        $plan[0].Prefix | Should Be '140.124.128.0/17'
        $script:fakeRoutes += [pscustomobject]@{ DestinationPrefix='140.124.128.0/17'; InterfaceIndex=42; NextHop='0.0.0.0' }
        $script:overrides['140.124.128.1'] = @($source,$script:fakeRoutes[2])
        @(Get-VpnRoutePlan (Get-VpnRouteSnapshot '192.0.2.9' 42)).Count | Should Be 0
    }

    It 'does not override an active child, a competing parent or a permanent route' {
        $script:fakeRoutes[0].DestinationPrefix = '140.124.0.0/16'
        $script:permanent = @([pscustomobject]@{ DestinationPrefix='140.124.128.0/17' })
        { Get-VpnRoutePlan (Get-VpnRouteSnapshot '192.0.2.9' 42) } | Should Throw 'persistent'
        $script:permanent = @()
        $script:fakeRoutes += [pscustomobject]@{ DestinationPrefix='140.124.0.0/16'; InterfaceIndex=3 }
        { Get-VpnRoutePlan (Get-VpnRouteSnapshot '192.0.2.9' 42) } | Should Throw 'Conflicting'
        $script:fakeRoutes[1].DestinationPrefix = '140.124.128.0/17'
        { Get-VpnRoutePlan (Get-VpnRouteSnapshot '192.0.2.9' 42) } | Should Throw 'Route conflict'
    }

    It 'splits a misrouted network into two exact halves' {
        $plan = @(Get-VpnRoutePlan (Get-VpnRouteSnapshot '192.0.2.9' 42))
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
        @(Get-VpnRoutePlan (Get-VpnRouteSnapshot '192.0.2.9' 42)).Count | Should Be 0
    }

    It 'ignores other adapters and other next hops' {
        @(Get-VpnRoutePlan (Get-VpnRouteSnapshot '192.0.2.9' 43)).Count | Should Be 0
        @(Get-VpnRoutePlan (Get-VpnRouteSnapshot '192.0.2.8' 42)).Count | Should Be 0
    }

    It 'preserves more specific exceptions' {
        $script:overrides['198.51.100.1'] = [pscustomobject]@{ InterfaceIndex=5; DestinationPrefix='198.51.100.1/32' }
        $plan = @(Get-VpnRoutePlan (Get-VpnRouteSnapshot '192.0.2.9' 42))
        $plan.Count | Should Be 1
        $plan[0].Prefix | Should Be '198.51.100.128/25'
    }

    It 'fails closed on an existing child route' {
        $script:fakeRoutes += [pscustomobject]@{ DestinationPrefix='198.51.100.0/25'; InterfaceIndex=3 }
        { Get-VpnRoutePlan (Get-VpnRouteSnapshot '192.0.2.9' 42) } | Should Throw
    }

    It 'rolls back only the new temporary route if verification fails' {
        $plan = @(Get-VpnRoutePlan (Get-VpnRouteSnapshot '192.0.2.9' 42))
        Mock New-NetRoute { [pscustomobject]@{ RouteMetric = 7 } }
        $script:fakeRoutes += [pscustomobject]@{
            InterfaceIndex=42; DestinationPrefix=$plan[0].Prefix; RouteMetric=7; NextHop='0.0.0.0'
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
            InterfaceIndex=42; DestinationPrefix=$repair.Prefix; RouteMetric=7; NextHop='0.0.0.0'
            ValidLifetime=[timespan]::MaxValue
        })
        Mock Remove-NetRoute {}
        Remove-VpnRouteRepairs @($repair)
        Assert-MockCalled Remove-NetRoute -Exactly -Times 0 -Scope It
    }
}
