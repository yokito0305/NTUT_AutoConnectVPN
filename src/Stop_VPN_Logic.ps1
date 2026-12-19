# 檔案名稱: D:\Program Files\script\src\Stop_VPN_Logic.ps1

param(
    [switch] $AlreadyElevated
)

function Test-IsAdministrator {
    $currentUser = [Security.Principal.WindowsIdentity]::GetCurrent()
    $principal = [Security.Principal.WindowsPrincipal]::new($currentUser)
    return $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}

function Assert-Elevation {
    if (Test-IsAdministrator) { return }

    if ($AlreadyElevated) {
        Write-Host "Unable to obtain administrative privileges to stop VPN." -ForegroundColor Red
        exit 1
    }

    $argList = @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', "`"$PSCommandPath`"", '-AlreadyElevated')
    Start-Process -FilePath 'powershell.exe' -Verb RunAs -WindowStyle Hidden -ArgumentList $argList
    exit
}

# Elevate once when invoked directly to avoid repeated prompts when chained
if ($MyInvocation.InvocationName -ne '.') {
    Assert-Elevation
}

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
$PidFile = Get-VpnConfig -ConfigKey 'PidFile' -RootDir $RootDir
$LogFile = Get-VpnConfig -ConfigKey 'LogFile' -RootDir $RootDir

# --- Load shared library ---
$env:LOGFILE = $LogFile

$LibPath = Join-Path $ScriptRoot 'lib\vpn_common.ps1'
if (Test-Path $LibPath) {
    . $LibPath
} else {
    Write-Host "Error: lib not found at $LibPath"
    exit 1
}

. (Join-Path $ScriptRoot 'lib\vpn_cleanup.ps1')

function Invoke-StopVpnLogic {
    param(
        [string] $PidPath = $PidFile,
        [string] $LogPath = $LogFile
    )

    $env:LOGFILE = $LogPath

    Write-Log "Stop_VPN invoked via batch"
    if (-not (Test-Path -LiteralPath $PidPath)) {
        Write-Log "Stop requested but PID file not found: $PidPath"
        return
    }
    try {
        $servicePid = [int](Get-Content -LiteralPath $PidPath -Raw)
        $monitor = Get-Process -Id $servicePid -ErrorAction Stop
        $service = Get-CimInstance Win32_Process -Filter "ProcessId=$servicePid" -ErrorAction Stop
        $expected = Join-Path $ScriptRoot 'AutoVPN_Service.ps1'
        if ($monitor.ProcessName -notin 'powershell','pwsh' -or
            $service.CommandLine -notmatch [regex]::Escape($expected) -or $monitor.HasExited) {
            throw 'Monitor identity changed.'
        }
        # Never terminate an OpenConnect owned by another application.
        $children = @(Get-CimInstance Win32_Process -Filter "ParentProcessId=$servicePid AND Name='openconnect.exe'" -ErrorAction Stop)
        if ($children.Count -gt 1) { throw 'Ambiguous OpenConnect process.' }
        $client = $null
        if ($children.Count) {
            $client = Get-Process -Id $children[0].ProcessId -ErrorAction Stop
            if ($client.ProcessName -ne 'openconnect' -or $client.StartTime -lt $monitor.StartTime) {
                throw 'Client identity changed.'
            }
        }
        $monitor.Kill()
        if (-not $monitor.WaitForExit(5000)) { throw 'Monitor stop timed out.' }
        if ($client -and -not $client.HasExited) {
            $client.Kill()
            if (-not $client.WaitForExit(5000)) { throw 'Tunnel stop timed out.' }
        }
        if ((Get-Content -LiteralPath $PidPath -Raw).Trim() -ne "$servicePid") { throw 'Service changed.' }
        Remove-Item -LiteralPath $PidPath -ErrorAction Stop
        Wait-VpnRouteCleanup -StatePath (Join-Path $RootDir 'vpn_routes.state')
        Write-Log 'VPN stopped from batch.'
    } catch {
        Write-Log "Stop or route cleanup failed: $($_.Exception.Message)"
        throw
    }
}

if ($MyInvocation.InvocationName -ne '.') {
    Invoke-StopVpnLogic
}
