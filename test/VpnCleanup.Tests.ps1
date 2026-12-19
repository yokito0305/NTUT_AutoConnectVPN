. (Join-Path $PSScriptRoot '..\src\lib\vpn_routes.ps1')
. (Join-Path $PSScriptRoot '..\src\lib\vpn_cleanup.ps1')

Describe 'Session-owned VPN split route cleanup' {
    # All network and process operations are stand-ins, including reads.
    function Get-NetRoute {
        [CmdletBinding()] param($AddressFamily, $PolicyStore, $InterfaceIndex, $DestinationPrefix, $NextHop)
        if ($PolicyStore -eq 'PersistentStore') { return $case.permanent }
        if ($DestinationPrefix) {
            return $case.active | Where-Object {
                $_.InterfaceIndex -eq $InterfaceIndex -and $_.DestinationPrefix -eq $DestinationPrefix -and $_.NextHop -eq $NextHop
            }
        }
        if ($PolicyStore -ne 'ActiveStore' -or $AddressFamily -ne 'IPv4') { throw 'Unexpected route query' }
        $case.active
    }
    function Get-NetAdapter {
        [CmdletBinding()] param($InterfaceIndex,[switch]$IncludeHidden)
        [pscustomobject]@{ InterfaceIndex=42; InterfaceGuid=$case.adapter }
    }
    function Get-CimInstance {
        [CmdletBinding()] param($ClassName,$Property)
        [pscustomobject]@{ LastBootUpTime=$case.boot }
    }
    function Get-Process { param($Name,$Id,$ErrorAction) if ($Name) { return $case.running }; $case.client }
    function Get-NetIPAddress {
        [CmdletBinding()] param($AddressFamily,$PolicyStore,$InterfaceIndex,$IPAddress,$AddressState)
        $case.addresses
    }
    function Find-NetRoute {
        param($RemoteIPAddress)
        if ($case.campus) {
            $half = if ($RemoteIPAddress -eq '140.124.0.1') { '140.124.0.0/17' } else { '140.124.128.0/17' }
            $direct = $case.active | Where-Object { $_.DestinationPrefix -eq $half }
            $source = if ($case.wrongSource -and $RemoteIPAddress -eq '140.124.128.1') { '192.0.2.8' } else { '192.0.2.9' }
            [pscustomobject]@{ IPAddress=$source; InterfaceIndex=42 }
            if ($direct) { return $direct }
            return $case.split
        }
        if (-not $case.repair) { return $case.split }
        $half = if ($RemoteIPAddress -eq '198.51.100.1') { '198.51.100.0/25' } else { '198.51.100.128/25' }
        $direct = $case.active | Where-Object { $_.DestinationPrefix -eq $half }
        if ($direct) { return $direct }
        [pscustomobject]@{ InterfaceIndex=6; DestinationPrefix='0.0.0.0/0' }
    }
    function Remove-NetRoute {
        [CmdletBinding(SupportsShouldProcess)]
        param($InterfaceIndex,$DestinationPrefix,$NextHop,$RouteMetric,$Protocol,$PolicyStore,$InputObject)
        if ($InputObject) {
            if (-not ($case.repair -or $case.campus) -or $InputObject.NextHop -ne '0.0.0.0') { throw 'Unexpected lease removal' }
            $case.events.Add("release $($InputObject.DestinationPrefix)")
            if ($case.leaseFailure) { throw 'simulated lease failure' }
            $case.active = @($case.active | Where-Object { $_ -ne $InputObject })
            return
        }
        if ($PolicyStore -ne 'ActiveStore' -or $InterfaceIndex -ne 42 -or $NextHop -ne '192.0.2.9' -or
            $RouteMetric -ne 1 -or $Protocol -ne 'NetMgmt') { throw 'Unexpected removal parameters' }
        $case.events.Add("remove $DestinationPrefix")
        if ($case.fail) { throw 'simulated removal error' }
        if (-not $case.ignore) {
            $case.active = @($case.active | Where-Object {
                $_.InterfaceIndex -ne $InterfaceIndex -or $_.NextHop -ne $NextHop -or
                $_.DestinationPrefix -ne $DestinationPrefix
            })
        }
    }
    function New-NetRoute {
        [CmdletBinding()]
        param($InterfaceIndex,$DestinationPrefix,$NextHop,$RouteMetric,$PolicyStore,$ValidLifetime,$PreferredLifetime)
        if (-not ($case.repair -or $case.campus)) { throw 'Unexpected route creation' }
        if ($case.campus) {
            if ($PolicyStore -ne 'ActiveStore' -or $InterfaceIndex -ne 42 -or $NextHop -ne '0.0.0.0' -or
                $ValidLifetime.TotalSeconds -ne 90 -or $PreferredLifetime.TotalSeconds -ne 90) { throw 'Unsafe route' }
            $case.events.Add("create $DestinationPrefix")
        }
        $child = [pscustomobject]@{ InterfaceIndex=$InterfaceIndex; DestinationPrefix=$DestinationPrefix
            NextHop=$NextHop; RouteMetric=$RouteMetric; ValidLifetime=$ValidLifetime }
        $case.active += $child
        $child
    }
    function Set-NetRoute {
        [CmdletBinding()] param($InputObject,$ValidLifetime,$PreferredLifetime)
        if (-not $case.campus -or $ValidLifetime.TotalSeconds -ne 90 -or $PreferredLifetime.TotalSeconds -ne 90) {
            throw 'Unexpected route update'
        }
        $case.events.Add("renew $($InputObject.DestinationPrefix)")
    }
    function Start-Process { throw 'Unexpected process launch' }
    function Write-Log { param($Message) $case.logs.Add($Message) }
    function Enter-VpnCleanupLock { param($Kind,$Milliseconds) if ($case.busy) { throw 'Cleanup timeout' } }
    function Exit-VpnCleanupLock {}
    function New-TestSplit {
        param($Prefix='198.51.100.0/24', $Address='192.0.2.9', $Index=42)
        [pscustomobject]@{ InterfaceIndex=$Index; NextHop=$Address; DestinationPrefix=$Prefix; Protocol='NetMgmt'; RouteMetric=1 }
    }
    function Save-TestRecord {
        param([string[]]$Existing)
        $snapshot = Get-VpnRouteSnapshot '192.0.2.9' 42
        Save-VpnSessionRoutes $case.path $snapshot '192.0.2.9' $Existing
    }
    function Invoke-TestLifecycle {
        param([string] $ExistingRoutes='', [long] $TickOffset=0)
        # Run the full watcher in an isolated installation with process and CIM
        # stand-ins. Its lock names and state file are private to this test.
        $fixture = Join-Path $TestDrive ([guid]::NewGuid().ToString('N'))
        $src = Join-Path $fixture 'src'
        $case.path = Join-Path $fixture 'vpn_routes.state'
        New-Item -Path "$src\lib" -ItemType Directory -Force | Out-Null
        Copy-Item -LiteralPath "$PSScriptRoot\..\src\Watch_VpnRoutes.ps1" -Destination $src
        Copy-Item -LiteralPath "$PSScriptRoot\..\src\lib\vpn_routes.ps1" -Destination "$src\lib"
        $lib = Get-Content -LiteralPath "$PSScriptRoot\..\src\lib\vpn_cleanup.ps1" -Raw
        Set-Content -LiteralPath "$src\lib\vpn_cleanup.ps1" -Value ($lib.Replace('NTUT_AutoConnectVPN_', [guid]::NewGuid().ToString('N')))
        Set-Content -LiteralPath "$src\lib\vpn_common.ps1" -Value 'function Write-Log { param($Message) $case.logs.Add($Message) }'
        $case.addresses = @([pscustomobject]@{ IPAddress='192.0.2.9'; AddressState='Preferred'; InterfaceIndex=42 })
        $case.client = [pscustomobject]@{ ProcessName='openconnect'; HasExited=$false; StartTime=[datetime]::Now }
        $case.client | Add-Member ScriptMethod WaitForExit {
            if (-not (Test-Path -LiteralPath $case.path)) { throw 'No record while connected' }
            if ($case.renew -and $args.Count) {
                if ($args[0] -ne 30000) { throw 'Unexpected renewal interval' }
                $case.renew = $false
                return $false
            }
            $case.events.Add('exit')
            $this.HasExited = $true
            if ($args.Count) { return $true }
        }
        $ticks = $case.client.StartTime.ToUniversalTime().Ticks + $TickOffset
        & "$src\Watch_VpnRoutes.ps1" -OpenConnectId 222 -TunnelAddress '192.0.2.9' -ClientTicks $ticks -ExistingRoutes $ExistingRoutes
        return $LASTEXITCODE
    }
    BeforeEach {
        $script:case = @{
            path=(Join-Path $TestDrive ([guid]::NewGuid().ToString() + '.state'))
            split=(New-TestSplit); adapter=[guid]::NewGuid(); boot=[datetime]::Today.AddDays(-1)
            logs=[Collections.Generic.List[string]]::new()
            events=[Collections.Generic.List[string]]::new()
            addresses=@(); permanent=@()
        }
        $case.active = @($case.split)
    }

    It 'removes only new self-hop parents and protects baseline, host, default and other routes' {
        $case.active += New-TestSplit '203.0.113.0/24'
        $case.active += New-TestSplit '0.0.0.0/0'
        $case.active += New-TestSplit '203.0.113.7/32'
        $case.active += New-TestSplit -Index 8
        $case.active += New-TestSplit -Address '192.0.2.8'
        Save-TestRecord @('42/203.0.113.0/24') | Should Be $true
        Clear-VpnSessionRoutes $case.path
        ($case.events -join ',') | Should Be 'remove 198.51.100.0/24'
        $case.active.Count | Should Be 5
        Test-Path $case.path | Should Be $false
        ($case.logs -join ',') | Should Not Match '192\.0\.2\.9'
    }

    It 'never adopts a pre-existing matching parent' {
        Save-TestRecord @('42/198.51.100.0/24') | Should Be $false
        Test-Path $case.path | Should Be $false
    }

    It 'treats an already removed route as complete and repeated cleanup as harmless' {
        Save-TestRecord | Should Be $true
        $case.active = @()
        Clear-VpnSessionRoutes $case.path
        Clear-VpnSessionRoutes $case.path
        $case.events.Count | Should Be 0
        Test-Path $case.path | Should Be $false
    }

    It 'checks all entries for permanent replacements before removing anything' {
        $case.active += New-TestSplit '203.0.113.0/24'
        Save-TestRecord | Should Be $true
        $case.permanent = @($case.active[1])
        { Clear-VpnSessionRoutes $case.path } | Should Throw 'persistent'
        $case.events.Count | Should Be 0
        Test-Path $case.path | Should Be $true
    }

    It 'protects changed metrics and protocols' {
        Save-TestRecord | Should Be $true
        $case.split.RouteMetric = 2
        { Clear-VpnSessionRoutes $case.path } | Should Throw 'changed'
        $case.split.RouteMetric = 1
        $case.split.Protocol = 'Local'
        { Clear-VpnSessionRoutes $case.path } | Should Throw 'changed'
        $case.events.Count | Should Be 0
    }

    It 'refuses a reused adapter index or a different Windows boot' {
        Save-TestRecord | Should Be $true
        $original = $case.adapter
        $case.adapter = [guid]::NewGuid()
        { Clear-VpnSessionRoutes $case.path } | Should Throw 'changed'
        $case.adapter = $original
        $case.boot = $case.boot.AddDays(1)
        { Clear-VpnSessionRoutes $case.path } | Should Throw 'changed'
        $case.events.Count | Should Be 0
    }

    It 'does not clean while a tunnel is active or a recovered address is still in use' {
        Save-TestRecord | Should Be $true
        $case.running = $true
        { Clear-VpnSessionRoutes $case.path } | Should Throw 'still active'
        $case.running = $null
        $case.addresses = @([pscustomobject]@{ IPAddress='192.0.2.9'; AddressState='Preferred' })
        { Get-VpnRouteBaseline $case.path } | Should Throw 'in use'
        $case.events.Count | Should Be 0
    }

    It 'recovers an abandoned record before taking a fresh baseline' {
        Save-TestRecord | Should Be $true
        $case.active += New-TestSplit -Address '192.0.2.8'
        $case.addresses = @([pscustomobject]@{ IPAddress='192.0.2.9'; AddressState='Deprecated' })
        $baseline = @(Get-VpnRouteBaseline $case.path)
        $baseline.Count | Should Be 1
        $baseline[0].NextHop | Should Be '192.0.2.8'
        Test-Path $case.path | Should Be $false
    }

    It 'retains a failed record and blocks tray reconnect without retrying removal' {
        Save-TestRecord | Should Be $true
        $case.fail = $true
        { Clear-VpnSessionRoutes $case.path } | Should Throw 'removal error'
        { Wait-VpnRouteCleanup $case.path } | Should Throw 'incomplete'
        $case.events.Count | Should Be 1
        Test-Path $case.path | Should Be $true
    }

    It 'verifies that a successful removal actually took effect' {
        Save-TestRecord | Should Be $true
        $case.ignore = $true
        { Clear-VpnSessionRoutes $case.path } | Should Throw 'verified'
        Test-Path $case.path | Should Be $true
    }

    It 'stops if the guard is still working' {
        $case.busy = $true
        { Get-VpnRouteBaseline $case.path } | Should Throw 'timeout'
        $case.events.Count | Should Be 0
    }

    It 'never overwrites or acts on an invalid record' {
        Set-Content -LiteralPath $case.path -Value 'invalid'
        { Save-TestRecord } | Should Throw
        { Get-VpnRouteBaseline $case.path } | Should Throw
        $case.events.Count | Should Be 0
    }

    It 'keeps watching a healthy parent until exit then cleans it before returning success' {
        Invoke-TestLifecycle | Should Be 0
        ($case.events -join ',') | Should Be 'exit,remove 198.51.100.0/24'
        Test-Path $case.path | Should Be $false
    }

    It 'does not claim a parent passed from the original baseline' {
        Invoke-TestLifecycle '42/198.51.100.0/24,42/203.0.113.0/24' | Should Be 0
        $case.events.Count | Should Be 0
        Test-Path $case.path | Should Be $false
    }

    It 'refuses a recycled process ID before registering any route' {
        Invoke-TestLifecycle -TickOffset 1 | Should Be 1
        ($case.logs -join ',') | Should Match 'process changed'
        $case.events.Count | Should Be 0
    }

    It 'returns a failure to the service if cleanup fails after exit' {
        $case.fail = $true
        Invoke-TestLifecycle | Should Be 1
        ($case.events -join ',') | Should Be 'exit,remove 198.51.100.0/24'
        ($case.logs -join ',') | Should Match 'Route cleanup failed. Automatic reconnect disabled'
        Test-Path $case.path | Should Be $true
    }

    It 'releases both temporary children before removing their parent' {
        $case.repair = $true
        Invoke-TestLifecycle | Should Be 0
        ($case.events -join ',') | Should Be 'exit,release 198.51.100.0/25,release 198.51.100.128/25,remove 198.51.100.0/24'
        $case.active.Count | Should Be 0
    }

    It 'blocks reconnect until failed child leases have expired' {
        $case.repair = $true
        $case.leaseFailure = $true
        Invoke-TestLifecycle | Should Be 1
        { Wait-VpnRouteCleanup $case.path } | Should Throw 'lease'
        $path = $case.path + '.lease'
        [IO.File]::SetLastWriteTimeUtc($path, [datetime]::UtcNow.AddSeconds(-95))
        Wait-VpnRouteCleanup $case.path
        Test-Path $path | Should Be $false
        $case.active.Count | Should Be 2
    }

    It 'installs, renews and releases both default campus halves without deleting the previous self-hop' {
        $case.campus = $true
        $case.renew = $true
        $case.split.DestinationPrefix = '140.124.0.0/16'
        $case.active += New-TestSplit '140.124.0.0/16' '192.0.2.8'
        Invoke-TestLifecycle | Should Be 0
        ($case.events -join ',') | Should Be 'create 140.124.0.0/17,create 140.124.128.0/17,renew 140.124.0.0/17,renew 140.124.128.0/17,exit,release 140.124.0.0/17,release 140.124.128.0/17,remove 140.124.0.0/16'
        ($case.logs -join ',') | Should Match 'Verified default VPN routes'
        ($case.logs -join ',') | Should Not Match 'Verified temporary VPN routes'
        $case.active.Count | Should Be 1
        $case.active[0].NextHop | Should Be '192.0.2.8'
        Test-Path $case.path | Should Be $false
    }

    It 'rolls back both default halves when Windows selects a different source on the second half' {
        $case.campus = $true
        $case.wrongSource = $true
        $case.split.DestinationPrefix = '140.124.0.0/16'
        Invoke-TestLifecycle | Should Be 1
        ($case.logs -join ',') | Should Match 'Automatic reconnect disabled.*source address'
        ($case.events -join ',') | Should Be 'create 140.124.0.0/17,create 140.124.128.0/17,release 140.124.0.0/17,release 140.124.128.0/17,exit,remove 140.124.0.0/16'
        $case.active.Count | Should Be 0
    }
}
