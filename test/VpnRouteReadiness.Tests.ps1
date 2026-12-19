. (Join-Path $PSScriptRoot '..\src\lib\vpn_routes.ps1')

Describe 'VPN network readiness before route selection' {
    # Stand-ins only. No call can reach the real network cmdlets or launch a client.
    function Get-NetIPAddress {
        [CmdletBinding()]
        param($AddressFamily, $PolicyStore)
        if ($AddressFamily -ne 'IPv4' -or $PolicyStore -ne 'ActiveStore') { throw 'Wrong address query' }
        $scenario.addressReads++
        & $scenario.readAddresses
    }
    function Get-NetRoute {
        [CmdletBinding()]
        param($AddressFamily, $PolicyStore)
        if ($AddressFamily -ne 'IPv4' -or $PolicyStore -ne 'ActiveStore') { throw 'Wrong route query' }
        $scenario.routeReads++
        & $scenario.readRoutes
    }
    function Find-NetRoute { param($RemoteIPAddress) $scenario.split }
    function New-NetRoute { throw 'Unexpected route creation' }
    function Remove-NetRoute { throw 'Unexpected route removal' }
    function Set-NetRoute { throw 'Unexpected route modification' }
    function Start-Process { throw 'Unexpected client launch' }
    function Write-Log { param($Message) $scenario.messages.Add($Message) }
    function Invoke-TestWatcher {
        function Get-Process { param($Id) $scenario.client }
        $src = Join-Path $TestDrive 'src'
        New-Item -ItemType Directory -Path "$src\lib" -Force | Out-Null
        Copy-Item -LiteralPath "$PSScriptRoot\..\src\Watch_VpnRoutes.ps1" -Destination $src
        Copy-Item -LiteralPath "$PSScriptRoot\..\src\lib\vpn_common.ps1","$PSScriptRoot\..\src\lib\vpn_routes.ps1" -Destination "$src\lib"
        Set-Content -LiteralPath "$src\lib\vpn_cleanup.ps1" -Value @'
function Enter-VpnCleanupLock {}
function Exit-VpnCleanupLock {}
'@
        $savedLog = $env:LOGFILE
        try {
            $env:LOGFILE = Join-Path $TestDrive ([guid]::NewGuid().ToString() + '.log')
            & "$src\Watch_VpnRoutes.ps1" -OpenConnectId 222 -TunnelAddress '192.0.2.9'
            [pscustomobject]@{
                ExitCode = $LASTEXITCODE
                Log = Get-Content -LiteralPath $env:LOGFILE -Raw
            }
        } finally {
            $env:LOGFILE = $savedLog
        }
    }

    BeforeEach {
        $script:scenario = @{}
        $scenario.addressReads = 0
        $scenario.routeReads = 0
        $scenario.messages = [Collections.Generic.List[string]]::new()
        $scenario.client = [pscustomobject]@{
            ProcessName = 'openconnect'; HasExited = $false; Waits = 0; ExitOnWait = $false
        }
        $scenario.client | Add-Member ScriptMethod WaitForExit {
            param($Milliseconds)
            if ($Milliseconds -lt 1 -or $Milliseconds -gt 500) { throw 'Invalid delay' }
            $this.Waits++
            return $this.ExitOnWait
        }
        $scenario.binding = [pscustomobject]@{
            InterfaceIndex = 42; IPAddress = '192.0.2.9'; AddressState = 'Preferred'
        }
        $scenario.split = [pscustomobject]@{
            InterfaceIndex = 42; NextHop = '192.0.2.9'
            DestinationPrefix = '198.51.100.0/24'; Protocol = 'NetMgmt'
        }
        $scenario.readAddresses = { $scenario.binding }
        $scenario.readRoutes = { $scenario.split }
    }

    It 'uses one snapshot without waiting or repairing a healthy route' {
        $snapshot = Wait-VpnRouteSnapshot $scenario.client '192.0.2.9'
        $snapshot.Candidates.Count | Should Be 2
        @(Get-VpnRoutePlan -Snapshot $snapshot).Count | Should Be 0
        $scenario.routeReads | Should Be 1
        $scenario.client.Waits | Should Be 0
        $scenario.messages.Count | Should Be 0
    }

    It 'waits for the new IP and its split route, ignoring the last session on the same adapter' {
        $scenario.readAddresses = {
            if ($scenario.addressReads -eq 1) {
                return [pscustomobject]@{ InterfaceIndex = 42; IPAddress = '192.0.2.8'; AddressState = 'Preferred' }
            }
            $scenario.binding.AddressState = if ($scenario.addressReads -eq 2) { 'Tentative' } else { 'Preferred' }
            $scenario.binding
        }
        $scenario.readRoutes = {
            [pscustomobject]@{
                InterfaceIndex = 42; NextHop = '192.0.2.8'
                DestinationPrefix = '198.51.100.0/24'; Protocol = 'NetMgmt'
            }
            if ($scenario.routeReads -gt 1) { $scenario.split }
        }
        $snapshot = Wait-VpnRouteSnapshot $scenario.client '192.0.2.9'
        $snapshot.Candidates.Count | Should Be 2
        $scenario.addressReads | Should Be 4
        $scenario.routeReads | Should Be 2
        $scenario.client.Waits | Should Be 3
        $scenario.messages.Count | Should Be 1
        $scenario.messages[0] | Should Match 'Waiting for VPN network configuration'
    }

    It 'bounds the wait for an unavailable IP without looking up routes' {
        $scenario.binding.AddressState = 'Deprecated'
        { Wait-VpnRouteSnapshot $scenario.client '192.0.2.9' } | Should Throw 'Deprecated'
        $scenario.addressReads | Should Be 31
        $scenario.client.Waits | Should Be 30
        $scenario.routeReads | Should Be 0
        $scenario.messages.Count | Should Be 1
    }

    It 'times out instead of treating unrelated routes as a healthy VPN' {
        $scenario.readRoutes = {
            [pscustomobject]@{ InterfaceIndex=7; NextHop='192.0.2.9'; DestinationPrefix='198.51.100.0/24'; Protocol='NetMgmt' }
            [pscustomobject]@{ InterfaceIndex=42; NextHop='192.0.2.9'; DestinationPrefix='198.51.100.0/24'; Protocol='Local' }
            [pscustomobject]@{ InterfaceIndex=42; NextHop='192.0.2.9'; DestinationPrefix='0.0.0.0/0'; Protocol='NetMgmt' }
            [pscustomobject]@{ InterfaceIndex=42; NextHop='192.0.2.9'; DestinationPrefix='192.0.2.9/32'; Protocol='NetMgmt' }
        }
        { Wait-VpnRouteSnapshot $scenario.client '192.0.2.9' } | Should Throw 'no matching IPv4 split route'
        $scenario.routeReads | Should Be 31
        $scenario.client.Waits | Should Be 30
        $scenario.messages.Count | Should Be 1
    }

    It 'fails immediately when the same address appears on two interfaces' {
        $scenario.readAddresses = {
            $scenario.binding
            [pscustomobject]@{ InterfaceIndex = 8; IPAddress = '192.0.2.9'; AddressState = 'Preferred' }
        }
        { Wait-VpnRouteSnapshot $scenario.client '192.0.2.9' } | Should Throw 'not unique'
        $scenario.client.Waits | Should Be 0
        $scenario.routeReads | Should Be 0
    }

    It 'fails immediately when Windows flags a duplicate address' {
        $scenario.binding.AddressState = 'Duplicate'
        { Wait-VpnRouteSnapshot $scenario.client '192.0.2.9' } | Should Throw 'duplicate VPN address'
        $scenario.client.Waits | Should Be 0
    }

    It 'stops before querying if OpenConnect already exited' {
        $scenario.client.HasExited = $true
        { Wait-VpnRouteSnapshot $scenario.client '192.0.2.9' } | Should Throw 'OpenConnect exited'
        $scenario.addressReads | Should Be 0
    }

    It 'stops the wait as soon as OpenConnect exits' {
        $scenario.readAddresses = {}
        $scenario.client.ExitOnWait = $true
        { Wait-VpnRouteSnapshot $scenario.client '192.0.2.9' } | Should Throw 'OpenConnect exited'
        $scenario.addressReads | Should Be 1
        $scenario.client.Waits | Should Be 1
    }

    It 'discards a matching route when the process exits during the query' {
        $scenario.readRoutes = { $scenario.client.HasExited = $true; $scenario.split }
        { Wait-VpnRouteSnapshot $scenario.client '192.0.2.9' } | Should Throw 'OpenConnect exited'
        $scenario.client.Waits | Should Be 0
    }

    It 'does not retry a real cmdlet error' {
        $scenario.readAddresses = { throw 'CIM unavailable' }
        { Wait-VpnRouteSnapshot $scenario.client '192.0.2.9' } | Should Throw 'CIM unavailable'
        $scenario.addressReads | Should Be 1
        $scenario.client.Waits | Should Be 0
    }

    It 'reports a healthy route after Windows finishes assigning the new IP' {
        $scenario.readAddresses = { if ($scenario.addressReads -ge 3) { $scenario.binding } }
        $result = Invoke-TestWatcher
        $result.ExitCode | Should Be 0
        $result.Log | Should Match 'Waiting for VPN network configuration'
        $result.Log | Should Match 'VPN route scope: 42 198.51.100.0/24'
        $result.Log | Should Not Match '192\.0\.2\.9'
        $result.Log | Should Match 'No eligible split route requires repair'
        $result.Log | Should Not Match 'Route check failed'
    }

    It 'signals the monitor to disable reconnect if only the previous split route remains' {
        $scenario.split.NextHop = '192.0.2.8'
        $result = Invoke-TestWatcher
        $result.ExitCode | Should Be 1
        $result.Log | Should Match 'Route check failed. Automatic reconnect disabled.'
        $result.Log | Should Match 'timed out.*no matching IPv4 split route'
        $result.Log | Should Not Match 'No eligible split route requires repair'
    }
}
