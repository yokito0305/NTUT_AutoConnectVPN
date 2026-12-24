# Elevated actions are opt-in and must still belong to the session shown in the tray.
param(
    [Parameter(Mandatory)] [ValidateSet('Disconnect','Reconnect','Repair')] [string] $Action,
    [Parameter(Mandatory)] [ValidateRange(1,2147483647)] [int] $MonitorId,
    [Parameter(Mandatory)] [ValidateRange(1,2147483647)] [int] $OpenConnectId,
    [ValidateSet('EspPreferred','HttpsOnly')] [string] $Transport = 'EspPreferred'
)

$ErrorActionPreference = 'Stop'
$RootDir = Split-Path -Parent $PSScriptRoot
. (Join-Path $RootDir 'config\config.ps1')
. (Join-Path $PSScriptRoot 'lib\vpn_common.ps1')
. (Join-Path $PSScriptRoot 'lib\vpn_cleanup.ps1')
$pidPath = Get-VpnConfig -RootDir $RootDir -ConfigKey PidFile
$env:LOGFILE = Get-VpnConfig -RootDir $RootDir -ConfigKey LogFile
$servicePath = Join-Path $PSScriptRoot 'AutoVPN_Service.ps1'

function Get-ActiveTunnelAddress {
    # Match the self-hop layout of the bundled Windows split-route script.
    $routes = Get-NetRoute -AddressFamily IPv4 -PolicyStore ActiveStore |
        Where-Object { $_.Protocol -eq 'NetMgmt' -and $_.NextHop -ne '0.0.0.0' -and $_.DestinationPrefix -notmatch '/(0|1|32)$' }
    $addresses = @(Get-NetIPAddress -AddressFamily IPv4 -AddressState Preferred | Where-Object {
        $binding = $_
        $routes | Where-Object { $_.InterfaceIndex -eq $binding.InterfaceIndex -and $_.NextHop -eq $binding.IPAddress }
    })
    if ($addresses.Count -ne 1) { throw 'Cannot uniquely identify a split tunnel.' }
    return $addresses[0].IPAddress
}

try {
    $monitor = Get-Process -Id $MonitorId
    $client = Get-Process -Id $OpenConnectId
    $service = Get-CimInstance Win32_Process -Filter "ProcessId=$MonitorId"
    $tunnel = Get-CimInstance Win32_Process -Filter "ProcessId=$OpenConnectId"
    if ((Get-Content -LiteralPath $pidPath -Raw).Trim() -ne "$MonitorId" -or
        $monitor.ProcessName -notin 'powershell','pwsh' -or
        $service.CommandLine -notmatch [regex]::Escape($servicePath) -or
        $client.ProcessName -ne 'openconnect' -or $tunnel.ParentProcessId -ne $MonitorId -or
        $client.StartTime -lt $monitor.StartTime -or $monitor.HasExited -or $client.HasExited) {
        throw 'Session changed. Cancelled.'
    }

    if ($Action -eq 'Repair') {
        $address = Get-ActiveTunnelAddress
        & (Join-Path $PSScriptRoot 'Watch_VpnRoutes.ps1') -OpenConnectId $OpenConnectId -TunnelAddress $address
        exit $LASTEXITCODE
    }

    # Avoid dropping a working tunnel if this user cannot decrypt the saved file.
    # This is a local preflight only. Authentication still belongs to the monitor.
    if ($Action -eq 'Reconnect') {
        $path = Get-VpnConfig -RootDir $RootDir -ConfigKey CredentialFile
        $saved = Import-Clixml -LiteralPath $path -ErrorAction Stop
        if ($saved -isnot [pscredential] -or !$saved.UserName -or !$saved.Password.Length) {
            throw 'No valid saved VPN credential. Current connection preserved.'
        }
        $saved.Password.Dispose()
    }

    # Stop the monitor first so it cannot interpret a manual stop as a dropped tunnel.
    $monitor.Kill()
    if (-not $monitor.WaitForExit(5000)) { throw 'Monitor stop timed out.' }
    if (-not $client.HasExited) { $client.Kill() }
    if (-not $client.WaitForExit(5000)) { throw 'Tunnel stop timed out.' }
    if ((Get-Content -LiteralPath $pidPath -Raw).Trim() -ne "$MonitorId") { throw 'Service changed.' }
    Remove-Item -LiteralPath $pidPath
    Write-Log 'VPN disconnected from tray.'
    Wait-VpnRouteCleanup -StatePath (Join-Path $RootDir 'vpn_routes.state')
    if ($Action -eq 'Reconnect') {
        Start-Sleep -Seconds 2
        if ((Test-Path $pidPath) -or (Get-Process -Name openconnect -ErrorAction SilentlyContinue)) {
            throw 'Another connection already exists.'
        }
        Start-Process -FilePath "$PSHOME\powershell.exe" -ArgumentList '-NoProfile','-NonInteractive','-ExecutionPolicy','Bypass','-File',('"' + $servicePath + '"'),'-AlreadyElevated','-TrayMode','-Transport',$Transport -WindowStyle Hidden
    }
} catch {
    Write-Log ("Tray action $Action cancelled: " + $_.Exception.Message)
    exit 1
}
