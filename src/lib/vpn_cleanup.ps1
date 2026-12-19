# One owner watches the OpenConnect split routes. A manual Repair can also
# hold a short-lived child route lease, but never adopts existing parents.
function Enter-VpnCleanupLock {
    param([string] $Kind, [int] $Milliseconds = 0)
    $mutex = [Threading.Mutex]::new($false, "Local\NTUT_AutoConnectVPN_$Kind")
    try {
        try { $held = $mutex.WaitOne($Milliseconds) }
        catch [Threading.AbandonedMutexException] { $held = $true }
        if (-not $held) { throw 'Previous route cleanup did not finish.' }
        return $mutex
    } catch {
        $mutex.Dispose()
        throw
    }
}

function Exit-VpnCleanupLock {
    param($Lock)
    if ($Lock) { $Lock.ReleaseMutex(); $Lock.Dispose() }
}

function Wait-VpnRouteCleanup {
    param([string] $StatePath, [switch] $Recover)
    $owner = Enter-VpnCleanupLock 'Routes' 10000
    try {
        $repair = Enter-VpnCleanupLock 'Repair' 5000
        try {
            # A failed child removal is not permission to delete it later.
            # Wait for the Windows lifetime to expire before another login.
            $leasePath = "$StatePath.lease"
            if (Test-Path -LiteralPath $leasePath -ErrorAction Stop) {
                if ([IO.File]::GetLastWriteTimeUtc($leasePath).AddSeconds(90) -gt [datetime]::UtcNow) {
                    throw 'Previous temporary route cleanup failed. Wait for the lease to expire.'
                }
                Remove-Item -LiteralPath $leasePath -ErrorAction Stop
            }
            if (Test-Path -LiteralPath $StatePath -ErrorAction Stop) {
                if (-not $Recover) { throw 'Previous route cleanup is incomplete. Reconnect cancelled.' }
                Clear-VpnSessionRoutes -StatePath $StatePath -Recover
            }
        } finally { Exit-VpnCleanupLock $repair }
    } finally { Exit-VpnCleanupLock $owner }
}

function Get-VpnRouteBaseline {
    param([string] $StatePath)
    Wait-VpnRouteCleanup -StatePath $StatePath -Recover
    # Capture before OpenConnect starts, not after its configuration script ran.
    Get-NetRoute -AddressFamily IPv4 -PolicyStore ActiveStore -ErrorAction Stop |
        Where-Object { $_.NextHop -ne '0.0.0.0' } |
        Select-Object InterfaceIndex,DestinationPrefix,NextHop
}

function Get-VpnAdapterIdentity {
    param([int] $Index)
    $adapter = @(Get-NetAdapter -InterfaceIndex $Index -IncludeHidden -ErrorAction Stop)
    if ($adapter.Count -ne 1 -or [guid]$adapter[0].InterfaceGuid -eq [guid]::Empty) {
        throw 'Cannot identify the VPN adapter.'
    }
    return ([guid]$adapter[0].InterfaceGuid).ToString()
}

function Get-VpnBootTime {
    (Get-CimInstance Win32_OperatingSystem -Property LastBootUpTime -ErrorAction Stop).LastBootUpTime.ToUniversalTime().Ticks
}

function Save-VpnSessionRoutes {
    param([string] $StatePath, $Snapshot, [string] $Address, [string[]] $ExistingRoutes)

    $index = $Snapshot.Candidates[0].InterfaceIndex
    $parents = @($Snapshot.Candidates.Parent | Sort-Object -Unique)
    $entries = @(foreach ($route in $Snapshot.Routes) {
        if ($route.InterfaceIndex -ne $index -or $route.NextHop -ne $Address -or
            $route.Protocol -ne 'NetMgmt' -or $route.DestinationPrefix -notin $parents -or
            "$index/$($route.DestinationPrefix)" -in $ExistingRoutes) { continue }
        [pscustomobject]@{ Prefix = $route.DestinationPrefix; Metric = [int]$route.RouteMetric }
    })
    if (-not $entries.Count) { return $false }
    $record = @{
        Version = 1; Boot = Get-VpnBootTime; Index = $index; Adapter = Get-VpnAdapterIdentity $index
        Address = $Address; Entries = $entries
    }
    # Windows DPAPI keeps the assigned address out of logs and protects the
    # record from edits. Never overwrite another session's unfinished record.
    Add-Type -AssemblyName System.Security
    $bytes = [Text.Encoding]::UTF8.GetBytes(($record | ConvertTo-Json -Depth 4 -Compress))
    $sealed = [Security.Cryptography.ProtectedData]::Protect($bytes, $null, 'CurrentUser')
    $stream = [IO.File]::Open($StatePath, 'CreateNew', 'Write', 'None')
    try { $stream.Write($sealed, 0, $sealed.Length) } finally { $stream.Dispose() }
    Write-Log "Tracking $($entries.Count) new VPN split route(s) for cleanup."
    return $true
}

function Get-VpnRecordedRoute {
    param($Routes, $Record, $Entry)
    $Routes | Where-Object {
        $_.InterfaceIndex -eq $Record.Index -and $_.DestinationPrefix -eq $Entry.Prefix -and
        $_.NextHop -eq $Record.Address
    }
}

function Clear-VpnSessionRoutes {
    param([string] $StatePath, [switch] $Recover)
    if (-not (Test-Path -LiteralPath $StatePath -ErrorAction Stop)) { return }
    Add-Type -AssemblyName System.Security
    $bytes = [Security.Cryptography.ProtectedData]::Unprotect([IO.File]::ReadAllBytes($StatePath), $null, 'CurrentUser')
    $record = [Text.Encoding]::UTF8.GetString($bytes) | ConvertFrom-Json -ErrorAction Stop
    if ($record.Version -ne 1 -or $record.Index -le 0 -or -not $record.Entries.Count -or
        ([ipaddress]$record.Address).AddressFamily -ne 'InterNetwork' -or $record.Address -eq '0.0.0.0') {
        throw 'Invalid VPN route cleanup record.'
    }
    if (Get-Process -Name openconnect -ErrorAction SilentlyContinue) { throw 'A tunnel is still active.' }
    $active = @(Get-NetRoute -AddressFamily IPv4 -PolicyStore ActiveStore -ErrorAction Stop)
    $owned = @(foreach ($entry in $record.Entries) {
        $found = @(Get-VpnRecordedRoute $active $record $entry)
        if (-not $found.Count) { continue }
        if ($found.Count -ne 1 -or $found[0].Protocol -ne 'NetMgmt' -or
            $found[0].RouteMetric -ne $entry.Metric -or @(Get-VpnRouteHalves $entry.Prefix).Count -ne 2) {
            throw 'Split route changed. Skipping automatic cleanup.'
        }
        $entry
    })
    if ($owned.Count) {
        if ($record.Adapter -ne (Get-VpnAdapterIdentity $record.Index) -or $record.Boot -ne (Get-VpnBootTime)) {
            throw 'VPN adapter or Windows boot session changed.'
        }
        if ($Recover) {
            $addresses = Get-NetIPAddress -AddressFamily IPv4 -PolicyStore ActiveStore -ErrorAction Stop
            if ($addresses | Where-Object { $_.IPAddress -eq $record.Address -and $_.AddressState -notin 'Deprecated','Invalid' }) {
                throw 'Previous VPN address is in use.'
            }
        }
        # Query the entire persistent store so an empty IPv4 subset is harmless.
        $permanent = @(Get-NetRoute -PolicyStore PersistentStore -ErrorAction Stop)
        foreach ($entry in $owned) {
            if (Get-VpnRecordedRoute $permanent $record $entry) { throw 'A persistent route is protected.' }
        }
        foreach ($entry in $owned) {
            if (Get-Process -Name openconnect -ErrorAction SilentlyContinue) { throw 'Another tunnel started.' }
            $filter = @{
                InterfaceIndex = $record.Index
                DestinationPrefix = $entry.Prefix
                NextHop = $record.Address
                RouteMetric = $entry.Metric
                Protocol = 'NetMgmt'
                PolicyStore = 'ActiveStore'
            }
            Remove-NetRoute @filter -Confirm:$false -ErrorAction Stop
        }
        $after = @(Get-NetRoute -AddressFamily IPv4 -PolicyStore ActiveStore -ErrorAction Stop)
        foreach ($entry in $owned) {
            if (Get-VpnRecordedRoute $after $record $entry) { throw 'VPN route cleanup could not be verified.' }
        }
    }
    Remove-Item -LiteralPath $StatePath -ErrorAction Stop
    Write-Log "VPN split route cleanup completed. Removed $($owned.Count) route(s)."
}
