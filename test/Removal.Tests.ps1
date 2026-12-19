# No real process lookup, termination, route operations, UAC or account access.
Describe 'Removal preparation in a disposable copy' {
    BeforeEach {
        $folder = Join-Path $TestDrive ('test copy ' + [Guid]::NewGuid().ToString('N'))
        $src = Join-Path $folder 'src'
        $entry = Join-Path $src 'Prepare_Removal.ps1'
        New-Item -Path "$src\lib","$folder\config" -ItemType Directory -Force | Out-Null
        Copy-Item -LiteralPath "$PSScriptRoot\..\src\Prepare_Removal.ps1" -Destination $entry
        Set-Content -LiteralPath "$folder\PidFile" -Value 111
        Set-Content -LiteralPath "$src\lib\vpn_common.ps1" -Value '# mock'
        Set-Content -LiteralPath "$src\lib\vpn_routes.ps1" -Value '# mock'
        Set-Content -LiteralPath "$src\lib\vpn_cleanup.ps1" -Value @'
function Wait-VpnRouteCleanup($StatePath, [switch]$Recover) {
    if (!$Recover -or $StatePath -ne "$RootDir\vpn_routes.state") { throw 'unexpected cleanup' }
    $events.Add('cleanup')
    if ($timeout) { throw 'cleanup timeout' }
}
'@
        Set-Content -LiteralPath "$folder\config\config.ps1" -Value @'
function Get-VpnConfig($RootDir,$ConfigKey) {
    if ($ConfigKey -notin 'PidFile','OpenConnectExe') { throw 'unexpected config request' }
    Join-Path $RootDir $ConfigKey
}
function Get-Process($Id,$Name,$ErrorAction) {
    if ($Name -eq 'openconnect') { if ($other) { return 'other' }; return }
    $mock = [pscustomobject]@{
        Id = $Id
        Handle = [IntPtr]1
        Path = if ($Id -eq 111) { "$PSHOME\powershell.exe" } else { $clientPath }
        StartTime = $base.AddSeconds($Id)
        SessionId = [Diagnostics.Process]::GetCurrentProcess().SessionId
        HasExited = $false
    }
    $mock | Add-Member ScriptMethod Kill { $events.Add("stop " + $this.Id); $this.HasExited = $true }
    $mock | Add-Member ScriptMethod WaitForExit { $this.HasExited -and !$stopTimeout }
    $mock
}
function Get-CimInstance($ClassName,$Filter) {
    if ($ClassName -ne 'Win32_Process') { throw 'unexpected WMI' }
    [pscustomobject]@{ CommandLine = $line; ParentProcessId = $parent }
}
function Start-Process { $events.Add('unexpected start'); throw 'no starts' }
function Import-Clixml { $events.Add('unexpected login'); throw 'no credentials' }
'@
        $savedLog = $env:LOGFILE
        $events = [Collections.Generic.List[string]]::new()
        $parent = 111
        $timeout = $other = $stopTimeout = $false
        $clientPath = Join-Path $folder 'OpenConnectExe'
        $line = '"{0}\powershell.exe" -NoProfile -NonInteractive -ExecutionPolicy Bypass -File "{1}\AutoVPN_Service.ps1" -AlreadyElevated -TrayMode' -f $PSHOME, $src
        $base = [datetime]::Today.ToUniversalTime()
        $before = $base.AddSeconds(111).Ticks
        $after = $base.AddSeconds(222).Ticks
    }

    AfterEach { $env:LOGFILE = $savedLog }

    It 'stops the monitor first, then the verified tunnel and waits for route recovery' {
        & $entry 111 222 $before $after
        $LASTEXITCODE | Should Be 0
        ($events -join ',') | Should Be 'stop 111,stop 222,cleanup'
        Test-Path -LiteralPath "$folder\PidFile" | Should Be $true
    }

    It 'accepts the BAT invocation, without starting any new process' {
        $line = 'powershell.exe -NoProfile -ExecutionPolicy Bypass -File "{0}\AutoVPN_Service.ps1"' -f $src
        & $entry 111 222 $before $after
        $LASTEXITCODE | Should Be 0
        ($events -join ',') | Should Be 'stop 111,stop 222,cleanup'
    }

    It 'rejects a PID reused since preview before stopping anything' {
        & $entry 111 222 $before ($after - 10)
        $LASTEXITCODE | Should Be 1
        $events.Count | Should Be 0
    }

    It 'rejects an unrelated parent, executable or invocation' {
        $parent = 999
        & $entry 111 222 $before $after
        $LASTEXITCODE | Should Be 1
        $parent = 111
        $clientPath = "$folder\someone-else"
        & $entry 111 222 $before $after
        $LASTEXITCODE | Should Be 1
        $clientPath = "$folder\OpenConnectExe"
        $line += ' -Other'
        & $entry 111 222 $before $after
        $LASTEXITCODE | Should Be 1
        $events.Count | Should Be 0
    }

    It 'does not stop the tunnel if the monitor is still running' {
        $stopTimeout = $true
        & $entry 111 222 $before $after
        $LASTEXITCODE | Should Be 1
        ($events -join ',') | Should Be 'stop 111'
    }

    It 'propagates cleanup timeouts and keeps recovery files' {
        $timeout = $true
        Set-Content -LiteralPath "$folder\vpn_routes.state" -Value 'mock'
        & $entry 111 222 $before $after
        $LASTEXITCODE | Should Be 1
        ($events -join ',') | Should Be 'stop 111,stop 222,cleanup'
        Test-Path -LiteralPath "$folder\vpn_routes.state" | Should Be $true
        Test-Path -LiteralPath "$folder\PidFile" | Should Be $true
    }

    It 'allows only route cleanup for an offline copy' {
        & $entry 0 0 0 0
        $LASTEXITCODE | Should Be 0
        ($events -join ',') | Should Be 'cleanup'
    }

    It 'requires the route guard to retire its lease itself' {
        Set-Content -LiteralPath "$folder\vpn_routes.state.lease" -Value 'mock'
        & $entry 0 0 0 0
        $LASTEXITCODE | Should Be 1
        Test-Path -LiteralPath "$folder\vpn_routes.state.lease" | Should Be $true
    }

    It 'rejects another active tunnel and incomplete identities' {
        $other = $true
        & $entry 0 0 0 0
        $LASTEXITCODE | Should Be 1
        & $entry 111 0 $before 0
        $LASTEXITCODE | Should Be 1
        $events.Count | Should Be 0
    }

    It 'keeps the BAT entry preview-only and the start command guarded' {
        $preview = Get-Content -LiteralPath "$PSScriptRoot\..\Remove_AutoVPN.bat" -Raw
        $preview | Should Match 'AutoVPN\.exe" --remove'
        $preview | Should Not Match 'RunAs|powershell|Stop_VPN|Start_VPN'
        $startLine = Get-Content -LiteralPath "$PSScriptRoot\..\Start_VPN.bat" | Where-Object { $_ -like 'powershell *' }
        $startLine | Should Match 'Local\\NTUT_AutoVPN_Maintenance'
        $startLine | Should Match 'if \(-not \$first\).+exit 1.+Start-Process'
        # Parse only. Do not execute either BAT file.
        $tokens = $errors = $null
        $code = $startLine.Substring($startLine.IndexOf('"')+1).TrimEnd('"')
        [void][System.Management.Automation.Language.Parser]::ParseInput($code, [ref]$tokens, [ref]$errors)
        $errors.Count | Should Be 0
    }
}
