# Original location: D:\Program Files\script\src\AutoVPN_Service.ps1

param(
    [switch] $AlreadyElevated,
    [switch] $TrayMode,
    [ValidateSet('EspPreferred','HttpsOnly')] [string] $Transport = 'EspPreferred'
)

function Test-IsAdministrator {
    $currentUser = [Security.Principal.WindowsIdentity]::GetCurrent()
    $principal = [Security.Principal.WindowsPrincipal]::new($currentUser)
    return $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}

function Ensure-Elevation {
    param(
        [switch] $HiddenWindow
    )

    if (Test-IsAdministrator) { return }

    if ($AlreadyElevated) {
        Write-Host "Elevation requested but administrative privileges were not granted." -ForegroundColor Red
        exit 1
    }

    $windowStyle = if ($HiddenWindow) { 'Hidden' } else { 'Normal' }
    $argList = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', "`"$PSCommandPath`"", '-AlreadyElevated')
    $argList += @('-Transport', $Transport)
    Start-Process -FilePath 'powershell.exe' -Verb RunAs -WindowStyle $windowStyle -ArgumentList $argList
    exit
}

# Elevate once when launched directly; keep background hidden by default
if ($MyInvocation.InvocationName -ne '.') {
    Ensure-Elevation -HiddenWindow
}

# --- Configuration ---
# Determine project root (parent of this script's folder) so scripts are relocatable
$ScriptRoot = if ($PSScriptRoot) { $PSScriptRoot } else { Split-Path -Parent $MyInvocation.MyCommand.Definition }
$RootDir = (Resolve-Path (Join-Path $ScriptRoot '..')).ProviderPath
$WorkDir = $RootDir

# Load configuration
$ConfigPath = Join-Path $RootDir 'config\config.ps1'
if (Test-Path $ConfigPath) {
    . $ConfigPath
} else {
    Write-Host "Error: configuration file not found at $ConfigPath"
    exit 1
}

# Get configuration values
$OpenConnectExe = Get-VpnConfig -ConfigKey 'OpenConnectExe' -RootDir $RootDir
$Server = Get-VpnConfig -ConfigKey 'VpnServer' -RootDir $RootDir
$PidFile = Get-VpnConfig -ConfigKey 'PidFile' -RootDir $RootDir
$LogFile = Get-VpnConfig -ConfigKey 'LogFile' -RootDir $RootDir
$Protocol = Get-VpnConfig -ConfigKey 'VpnProtocol' -RootDir $RootDir

# Validate configuration
if ($MyInvocation.InvocationName -ne '.' -and -not (Test-VpnConfig)) {
    exit 1
}

# --- Shared helpers (dot-source library) ---
# Set environment before dot-sourcing
$env:LOGFILE = $LogFile

# Load shared functions from library
$LibPath = Join-Path $ScriptRoot 'lib\vpn_common.ps1'
if (Test-Path $LibPath) {
    . $LibPath
} else {
    Write-Host "Error: lib not found at $LibPath"
    exit 1
}

. (Join-Path $ScriptRoot 'lib\vpn_routes.ps1')
. (Join-Path $ScriptRoot 'lib\vpn_cleanup.ps1')

# --- Initialization helpers ---
function Invoke-CredentialSetup {
    param([Parameter(Mandatory = $true)] [string] $SetupScript)

    if (-not (Test-Path $SetupScript)) {
        Write-Log ("Credential setup script missing: {0}" -f $SetupScript)
        Write-Host "Credential setup script not found: $SetupScript" -ForegroundColor Red
        exit
    }

    Write-Log ("Launching credential setup: {0}" -f $SetupScript)
    Start-Process -FilePath 'powershell.exe' -ArgumentList '-NoProfile','-ExecutionPolicy','Bypass','-File',"`"$SetupScript`"" -Wait -WindowStyle Normal
}

function Load-Credential {
    param([Parameter(Mandatory = $true)] [string[]] $Candidates)

    $credPath = $Candidates | Where-Object { Test-Path $_ } | Select-Object -First 1
    if (-not $credPath) { return $null }

    try {
        $cred = Import-Clixml -Path $credPath
        if ($cred -is [System.Management.Automation.PSCredential]) {
            return @{ Path = $credPath; Credential = $cred }
        }

        Write-Log "Imported credential was not a PSCredential object."
    } catch {
        Write-Log ("Failed to import credential file {0}: {1}" -f $credPath, $_)
    }

    return $null
}

function Get-CredentialData {
    param(
        [Parameter(Mandatory = $true)] [string[]] $Candidates,
        [Parameter(Mandatory = $true)] [string] $SetupScript
    )

    $credData = Load-Credential -Candidates $Candidates
    if ($credData) { return $credData }

    # The tray opens credential setup explicitly in the original user's process.
    if ($TrayMode) { return $null }

    Write-Log "No valid credential found. Triggering interactive setup."
    Invoke-CredentialSetup -SetupScript $SetupScript
    return (Load-Credential -Candidates $Candidates)
}

function Set-WorkingContext {
    param(
        [string] $PidPath = $PidFile,
        [string] $WorkingDirectory = $WorkDir
    )

    $PID | Out-File -FilePath $PidPath -Force -ErrorAction Stop
    Set-Location $WorkingDirectory
}

function Show-StatusWindow {
    param([string] $StatusScript)

    # Preserve the console status window for batch-only users.
    if ($TrayMode) { return }

    if (Test-Path $StatusScript) {
        Start-Process -FilePath 'powershell.exe' -ArgumentList '-NoProfile','-ExecutionPolicy','Bypass','-NoExit','-File',"`"$StatusScript`"" -WindowStyle Normal
    }
}

# Framework 4.x creates the stdin writer during Start(), including any BOM.
function Start-OpenConnect {
    param(
        [string] $Executable,
        [string] $Username,
        [string] $TargetServer,
        [string] $Protocol = 'gp',
        [ValidateSet('EspPreferred','HttpsOnly')] [string] $Transport = 'EspPreferred'
    )

    if ([string]::IsNullOrWhiteSpace($Username) -or $Username -match '[\s"\x00]') {
        throw 'Invalid VPN username.'
    }

    $psi = [System.Diagnostics.ProcessStartInfo]::new()
    $psi.FileName = $Executable
    # GlobalProtect uses ESP for UDP. OpenConnect's --no-dtls disables both.
    $option = if ($Transport -eq 'HttpsOnly') { ' --no-dtls' } else { '' }
    $psi.Arguments = "--protocol=$Protocol --user=$Username --passwd-on-stdin --non-inter$option $TargetServer"
    $psi.RedirectStandardInput = $true
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $psi.UseShellExecute = $false
    $psi.CreateNoWindow = $true

    $proc = [System.Diagnostics.Process]::new()
    $proc.StartInfo = $psi
    $encoding = [System.Text.UTF8Encoding]::new($false, $true)
    $started = $false
    try {
        if ($psi.PSObject.Properties['StandardInputEncoding']) {
            $psi.StandardInputEncoding = $encoding
            $started = $proc.Start()
        } else {
            $original = [Console]::InputEncoding
            try {
                [Console]::InputEncoding = $encoding
                $started = $proc.Start()
            } finally {
                [Console]::InputEncoding = $original
            }
        }
        if (-not $started -or $proc.StandardInput.Encoding.CodePage -ne 65001 -or
            $proc.StandardInput.Encoding.GetPreamble().Length -ne 0) {
            throw 'Cannot start OpenConnect with BOM-free stdin.'
        }
        [PSCustomObject]@{ Process = $proc; Started = $started }
    } catch {
        if ($started -and -not $proc.HasExited) { $proc.Kill() }
        $proc.Dispose()
        throw
    }
}

function Send-PasswordToProcess {
    param(
        [System.Diagnostics.Process] $Process,
        [System.Security.SecureString] $Password
    )

    $value = SecureStringToPlainText $Password
    if (-not $value -or $value -match '[\r\n\x00]') {
        throw 'A single non-empty password line is required.'
    }
    $Process.StandardInput.WriteLine($value)
    $Process.StandardInput.Close()
}

function Start-VpnRouteGuard {
    param([int] $OpenConnectId, [ipaddress] $TunnelAddress, [long] $ClientTicks, [object[]] $Baseline)

    $scriptPath = Join-Path $PSScriptRoot 'Watch_VpnRoutes.ps1'
    $arguments = @(
        '-NoProfile', '-NonInteractive', '-ExecutionPolicy', 'Bypass',
        '-File', "`"$scriptPath`"", '-OpenConnectId', $OpenConnectId,
        '-TunnelAddress', $TunnelAddress.IPAddressToString,
        '-ClientTicks', "$ClientTicks"
    )
    # Only entries with this next hop can overlap a newly assigned tunnel.
    $existing = @($Baseline | Where-Object { $_.NextHop -eq $TunnelAddress.IPAddressToString } |
        ForEach-Object { "$($_.InterfaceIndex)/$($_.DestinationPrefix)" })
    if ($existing.Count) { $arguments += @('-ExistingRoutes', ($existing -join ',')) }
    Start-Process -FilePath "$PSHOME\powershell.exe" -ArgumentList $arguments -WindowStyle Hidden -PassThru -ErrorAction Stop
}

# OpenConnect 9.12 (gpst.c, gnutls.c) can replace its HTTPS connection
# without exiting. Keep only known labels, the gateway endpoint and timer values.
function Get-OpenConnectEvent {
    param([string] $Line, [bool] $Connected)

    switch -Regex ($Line) {
        '^Connected to ((?:[0-9]{1,3}\.){3}[0-9]{1,3}):([0-9]{1,5})$' {
            $ip = $null
            $port = [int]$Matches[2]
            if ([ipaddress]::TryParse($Matches[1], [ref]$ip) -and $ip.IPAddressToString -eq $Matches[1] -and
                $port -gt 0 -and $port -le 65535) {
                return "Gateway $($ip.IPAddressToString):$port"
            }
        }
        '^Tunnel timeout \(rekey interval\) is ([0-9]{1,6}) minutes\.$' {
            return "Tunnel timeout: $($Matches[1]) min"
        }
        '^Portal set HIP report interval to ([0-9]{1,6}) minutes\)?\.$' {
            return "HIP interval: $($Matches[1]) min"
        }
        '^Did not receive ESP keys and matching gateway in GlobalProtect config; tunnel will be TLS only\.$' {
            return 'TLS only'
        }
        '^ESP tunnel connected; exiting HTTPS mainloop\.$' { return 'ESP connected' }
        '^Failed to connect ESP tunnel; using HTTPS instead\.$' { return 'ESP fallback to HTTPS' }
    }
    if (-not $Connected) { return }

    switch -Regex ($Line) {
        '^GlobalProtect HIP check due$' { return 'HIP check due' }
        '^GlobalProtect rekey due$' { return 'Rekey due' }
        '^GPST Dead Peer Detection detected dead peer!$' { return 'GPST peer timeout' }
        '^ESP detected dead peer$' { return 'ESP peer timeout' }
        '^Read error on SSL session:' { return 'TLS read error' }
        '^Write error on SSL session:' { return 'TLS write error' }
        '^Connected to HTTPS on .+ with ciphersuite ' { return 'HTTPS connected' }
        '^Gateway disconnected immediately after GET-tunnel request\.$' { return 'Gateway closed tunnel request' }
        '^Error fetching GET-tunnel HTTPS response\.$' { return 'Tunnel response error' }
        '^Reconnect failed$' { return 'Reconnect failed' }
    }
}

function Wait-VpnSession {
    param(
        [System.Diagnostics.Process] $Process,
        [string] $StatusScript,
        [int] $TimeoutSeconds = 60,
        [int] $StableSeconds = 30,
        [object[]] $Baseline
    )

    # Drain both pipes on the PowerShell thread. Event delegates run without
    # a PowerShell runspace. Never persist raw output (cookies or credentials).
    $readers = @($Process.StandardOutput, $Process.StandardError)
    $pending = @($readers[0].ReadLineAsync(), $readers[1].ReadLineAsync())
    $timer = [Diagnostics.Stopwatch]::StartNew()
    $connected = $false
    $guard = $null
    $routeCheckFailed = $false
    $authFailure = @(
        'auth-failed', 'authentication failed', 'failed to complete authentication',
        'invalid username or password', 'login failed', '(?:HTTP/\S+\s+|Unexpected )512\b',
        'user input required in non-interactive mode'
    ) -join '|'
    while ($pending[0] -or $pending[1] -or -not $Process.HasExited) {
        if (-not $connected -and $timer.Elapsed.TotalSeconds -ge $TimeoutSeconds) {
            Write-Log 'Tunnel setup timed out. No retry.'
            return $false
        }
        $progress = $false
        for ($i = 0; $i -lt $readers.Count; $i++) {
            if (-not $pending[$i] -or -not $pending[$i].IsCompleted) { continue }
            $progress = $true
            $line = $pending[$i].GetAwaiter().GetResult()
            if ($null -eq $line) {
                $pending[$i] = $null
                continue
            }
            $pending[$i] = $readers[$i].ReadLineAsync()
            # Only retain the time, never raw authentication output.
            if ($line -match '^Session authentication will expire at (?<expiry>(?:[A-Za-z]{3} [A-Za-z]{3} +\d{1,2} \d{2}:\d{2}:\d{2} \d{4}|\d{4}-\d{2}-\d{2}[ T]\d{2}:\d{2}:\d{2}(?:Z|[+-]\d{2}:\d{2})?))$') {
                Write-Log ("Session authentication will expire at " + $Matches.expiry)
            }
            if ($line -match $authFailure) {
                Write-Log 'Authentication failed or additional input required. No retry.'
                return $false
            }
            $diagnostic = Get-OpenConnectEvent -Line $line -Connected $connected
            if ($diagnostic) {
                # A busy log file must not end a healthy VPN session.
                try { Write-Log "OpenConnect event: $diagnostic" -ErrorAction Stop }
                catch { Write-Warning 'Could not write OpenConnect diagnostic event.' }
            }
            if (-not $connected -and $line -match '^Configured as (?<address>[0-9a-f:.]+).*?, with SSL') {
                $address = $Matches.address
                $connected = $true
                $timer.Restart()
                Write-Log 'VPN tunnel established.'
                if ($address -notlike '*:*') {
                    try {
                        $guard = Start-VpnRouteGuard -OpenConnectId $Process.Id -TunnelAddress $address -ClientTicks $Process.StartTime.ToUniversalTime().Ticks -Baseline $Baseline
                    } catch {
                        $routeCheckFailed = $true
                        Write-Log 'Could not start route check. Automatic reconnect disabled.'
                    }
                }
                Show-StatusWindow -StatusScript $StatusScript
            }
        }
        if (-not $progress) { Start-Sleep -Milliseconds 100 }
    }
    Write-Log ("OpenConnect exited (code {0})." -f $Process.ExitCode)
    $stable = $timer.Elapsed.TotalSeconds -ge $StableSeconds
    if ($guard) {
        $routeCheckFailed = -not $guard.WaitForExit(10000) -or $guard.ExitCode -ne 0
        $guard.Dispose()
    }
    # A repeatedly crashing client must not create a rapid re-login loop.
    return ($connected -and $stable -and -not $routeCheckFailed)
}

function Monitor-OpenConnect {
    param(
        [string] $Executable,
        [pscredential] $Credential,
        [string] $TargetServer,
        [string] $StatusScript,
        [string] $Protocol = 'gp',
        [ValidateSet('EspPreferred','HttpsOnly')] [string] $Transport = 'EspPreferred'
    )

    if (Get-Process -Name openconnect -ErrorAction SilentlyContinue) {
        Write-Log 'OpenConnect is already running. Skipping login.'
        return $false
    }

    $proc = $null
    try {
        try {
            $baseline = @(Get-VpnRouteBaseline -StatePath (Join-Path $RootDir 'vpn_routes.state'))
        } catch {
            Write-Log 'Route cleanup or baseline check failed. Login cancelled. No retry.'
            return $false
        }
        Write-Log "Attempting to connect to $TargetServer ..."
        Write-Log "VPN transport mode: $Transport"
        $proc = (Start-OpenConnect -Executable $Executable -Username $Credential.UserName -TargetServer $TargetServer -Protocol $Protocol -Transport $Transport).Process
        Send-PasswordToProcess -Process $proc -Password $Credential.Password
        return Wait-VpnSession -Process $proc -StatusScript $StatusScript -Baseline $baseline
    } catch {
        Write-Log ("VPN session error ({0}). No retry." -f $_.Exception.GetType().Name)
        return $false
    } finally {
        if ($proc) {
            try {
                if (-not $proc.HasExited) { $proc.Kill() }
            } finally {
                $proc.Dispose()
            }
        }
    }
}

# The controller can exit while a connected monitor is still running. Pin the
# verified files needed by future route guards and automatic reconnects here.
function Open-TrayRuntime {
    param([string] $Directory, [string] $Manifest)

    $handles = [Collections.Generic.List[IO.FileStream]]::new()
    $sha = [Security.Cryptography.SHA256]::Create()
    try {
        $names = @()
        foreach ($line in ($Manifest -split "\n")) {
            $expected, $relative = $line.Split('|')
            if ($expected -notmatch '^[0-9A-F]{64}$' -or
                $relative -notmatch '^(?:bin\\[^\\/:*?"<>|]+\.(?:exe|dll|js)|src\\(?:lib\\)?[\w-]+\.ps1|config\\config\.ps1)$') {
                throw 'Invalid tray runtime manifest.'
            }
            $file = [IO.File]::Open((Join-Path $Directory $relative), 'Open', 'Read', 'Read')
            $handles.Add($file)
            if ([BitConverter]::ToString($sha.ComputeHash($file)).Replace('-', '') -ne $expected) {
                throw 'Tray runtime file changed.'
            }
            $names += $relative
        }
        if ($names -notcontains 'bin\openconnect.exe' -or $names -notcontains 'src\Watch_VpnRoutes.ps1') {
            throw 'Missing tray runtime files.'
        }
        return $handles
    } catch {
        foreach ($file in $handles) { $file.Dispose() }
        throw
    } finally { $sha.Dispose() }
}

function New-VpnServiceMutex {
    return [System.Threading.Mutex]::new($false, 'Local\NTUT_AutoConnectVPN')
}

function Test-VpnMonitorRunning {
    param([Parameter(Mandatory)] [string] $PidPath)

    if (-not (Test-Path -LiteralPath $PidPath)) { return $false }
    $record = Get-Item -LiteralPath $PidPath -ErrorAction Stop
    $monitorId = 0
    $value = Get-Content -LiteralPath $PidPath -Raw -ErrorAction Stop
    if (-not [int]::TryParse($value, [ref]$monitorId) -or $monitorId -le 0) {
        Write-Log 'Ignoring invalid VPN monitor PID file.'
        return $false
    }

    # Windows can reuse a PID after shutdown. Only the original PowerShell
    # process could have written the file. Keep blocking if its time is unknown.
    $process = Get-Process -Id $monitorId -ErrorAction SilentlyContinue
    if (-not $process) { return $false }
    if ($process.ProcessName -in 'powershell','pwsh') {
        $started = $process.StartTime
        if (-not $started -or $started.ToUniversalTime() -le $record.LastWriteTimeUtc) { return $true }
    }
    Write-Log "Ignoring stale VPN monitor PID $monitorId (reused by another process)."
    return $false
}

function Start-VpnService {
    # Acquire before checking the PID file so simultaneous launches cannot race.
    $lock = New-VpnServiceMutex
    $runtime = @()
    $ownsLock = $false
    $ownsPid = $false
    try {
        try { $ownsLock = $lock.WaitOne(0) }
        catch [System.Threading.AbandonedMutexException] { $ownsLock = $true }
        if (-not $ownsLock) { return }

        if (Test-VpnMonitorRunning -PidPath $PidFile) {
            Write-Log 'VPN monitor service is already running.'
            return
        }
        if ($TrayMode) {
            try {
                $runtime = @(Open-TrayRuntime -Directory $RootDir -Manifest $env:NTUT_TRAY_RUNTIME)
            } catch {
                Write-Log 'Tray runtime check failed. Login cancelled. No retry.'
                return
            }
        }
        Set-WorkingContext -PidPath $PidFile -WorkingDirectory $WorkDir
        $ownsPid = $true
        Invoke-VpnLogRotation
        Write-Log "=== VPN monitor started (Service PID: $PID) ==="

        $credPath = Get-VpnConfig -ConfigKey 'CredentialFile' -RootDir $RootDir
        $setup = Join-Path $ScriptRoot 'Set_VPN_Credential.ps1'
        $data = Get-CredentialData -Candidates @($credPath) -SetupScript $setup
        if (-not $data) {
            Write-Log 'No valid saved credential. Stopping.'
            return
        }

        $session = @{
            Executable = $OpenConnectExe
            Credential = $data.Credential
            TargetServer = $Server
            StatusScript = Join-Path $ScriptRoot 'Check_VPN_Status.ps1'
            Protocol = $Protocol
            Transport = $Transport
        }
        $delay = Get-VpnConfig -ConfigKey 'ReconnectDelay' -RootDir $RootDir
        while (Monitor-OpenConnect @session) {
            Write-Log "Established tunnel ended. Reconnecting in $delay seconds."
            Start-Sleep -Seconds $delay
        }
        Write-Log 'VPN stopped. Review the log before restarting manually.'
    } finally {
        foreach ($file in $runtime) { $file.Dispose() }
        if ($ownsPid) { Remove-Item -LiteralPath $PidFile -ErrorAction SilentlyContinue }
        if ($ownsLock) { $lock.ReleaseMutex() }
        $lock.Dispose()
    }
}

if ($MyInvocation.InvocationName -ne '.') {
    Start-VpnService
}
