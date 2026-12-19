$repoRoot = Split-Path -Parent $PSScriptRoot
$autoScript = Join-Path $repoRoot 'src/AutoVPN_Service.ps1'
. $autoScript
# The dot-sourced service points logging at the installed copy. Never let a
# failed mock or assertion write test messages into the user's connection log.
$env:LOGFILE = $null

# Ensure Write-Log is available for tests (mock if lib not loaded)
if (-not (Get-Command Write-Log -ErrorAction SilentlyContinue)) {
    function Write-Log {
        param([string]$Message, [string]$LogPath)
        # Mock Write-Log for testing - does nothing
    }
}

Describe 'AutoVPN_Service credential handling' {
    It 'returns null when no credential candidate exists' {
        $result = Load-Credential -Candidates @('C:/nonexistent/path.xml')

        $result | Should Be $null
    }

    It 'imports the first available credential file' {
        $credentialPath = Join-Path $TestDrive 'vpn_cred.xml'
        $cred = New-Object System.Management.Automation.PSCredential ('userA', (ConvertTo-SecureString -String 'secret' -AsPlainText -Force))
        $cred | Export-Clixml -Path $credentialPath

        $result = Load-Credential -Candidates @('C:/missing/first.xml', $credentialPath)

        $result.Path | Should Be $credentialPath
        $result.Credential.UserName | Should Be 'userA'
    }

    It 'returns null when credential file is corrupted or invalid type' {
        Mock Write-Log {}
        $corruptPath = Join-Path $TestDrive 'corrupt.xml'
        'invalid xml content' | Out-File $corruptPath

        $result = Load-Credential -Candidates @($corruptPath)

        $result | Should Be $null
    }
}

Describe 'AutoVPN_Service working context' {
    It 'writes PID to specified file' {
        $originalLocation = Get-Location
        $testPidFile = Join-Path $TestDrive 'test.pid'

        Set-WorkingContext -PidPath $testPidFile -WorkingDirectory $TestDrive

        Test-Path $testPidFile | Should Be $true
        $content = Get-Content $testPidFile
        $content | Should Be $PID
        Set-Location $originalLocation
    }

    It 'changes working directory to specified path' {
        $originalLocation = Get-Location
        $testDir = Join-Path $TestDrive 'workdir'
        New-Item -Path $testDir -ItemType Directory -Force | Out-Null

        Set-WorkingContext -PidPath (Join-Path $TestDrive 'dummy.pid') -WorkingDirectory $testDir

        $currentLocation = Get-Location
        $currentLocation.Path | Should Be $testDir
        
        # Restore original location
        Set-Location $originalLocation
    }
}

Describe 'AutoVPN_Service OpenConnect operations' {
    It 'Start-OpenConnect returns object with Process and Started properties' {
        $result = Start-OpenConnect -Executable 'cmd.exe' -Username 'testuser' -TargetServer 'vpn.test.com'

        $result.Process | Should Not Be $null
        $result.Started | Should Be $true
        $result.Process.GetType().Name | Should Be 'Process'

        # Cleanup
        if ($result.Process -and -not $result.Process.HasExited) {
            $result.Process.Kill()
            $result.Process.WaitForExit(1000)
        }
    }

    It 'Start-OpenConnect configures ProcessStartInfo correctly' {
        $result = Start-OpenConnect -Executable 'cmd.exe' -Username 'user123' -TargetServer 'server.example.com'

        $psi = $result.Process.StartInfo
        $psi.FileName | Should Be 'cmd.exe'
        $psi.RedirectStandardInput | Should Be $true
        $psi.RedirectStandardOutput | Should Be $true
        $psi.RedirectStandardError | Should Be $true
        $psi.UseShellExecute | Should Be $false
        $psi.CreateNoWindow | Should Be $true

        # Cleanup
        if ($result.Process -and -not $result.Process.HasExited) {
            $result.Process.Kill()
            $result.Process.WaitForExit(1000)
        }
    }
}

Describe 'Tray credential failure' {
    It 'never prompts for or retries credential setup in the elevated tray worker' {
        $TrayMode = $true
        Mock Load-Credential { return $null }
        Mock Invoke-CredentialSetup { throw 'Unexpected elevated setup' }
        Get-CredentialData -Candidates @('missing.xml') -SetupScript 'setup.ps1' | Should Be $null
        Assert-MockCalled Load-Credential -Times 1 -Exactly -Scope It
        Assert-MockCalled Invoke-CredentialSetup -Times 0 -Exactly -Scope It
    }
}

Describe 'AutoVPN_Service Get-CredentialData' {
    Mock Invoke-CredentialSetup { throw 'Unexpected interactive setup' }

    It 'returns credential data when valid credential exists' {
        $credPath = Join-Path $TestDrive 'found.xml'
        $cred = New-Object System.Management.Automation.PSCredential ('founduser', (ConvertTo-SecureString 'foundpass' -AsPlainText -Force))
        $cred | Export-Clixml -Path $credPath
        $dummySetup = Join-Path $TestDrive 'setup.ps1'

        $result = Get-CredentialData -Candidates @($credPath) -SetupScript $dummySetup

        $result | Should Not Be $null
        $result.Credential.UserName | Should Be 'founduser'
        $result.Path | Should Be $credPath
    }

    It 'prefers first valid credential when multiple exist' {
        $cred1Path = Join-Path $TestDrive 'cred1.xml'
        $cred2Path = Join-Path $TestDrive 'cred2.xml'
        $cred1 = New-Object System.Management.Automation.PSCredential ('user1', (ConvertTo-SecureString 'pass1' -AsPlainText -Force))
        $cred2 = New-Object System.Management.Automation.PSCredential ('user2', (ConvertTo-SecureString 'pass2' -AsPlainText -Force))
        $cred1 | Export-Clixml -Path $cred1Path
        $cred2 | Export-Clixml -Path $cred2Path
        $dummySetup = Join-Path $TestDrive 'setup.ps1'

        $result = Get-CredentialData -Candidates @($cred1Path, $cred2Path) -SetupScript $dummySetup

        $result.Credential.UserName | Should Be 'user1'
        $result.Path | Should Be $cred1Path
    }
}

Describe 'Tray runtime handoff' {
    BeforeEach {
        $root = Join-Path $TestDrive 'runtime'
        New-Item -ItemType Directory -Force -Path "$root\bin","$root\src" | Out-Null
        $files = @('bin\openconnect.exe','src\Watch_VpnRoutes.ps1')
        $manifest = ($files | ForEach-Object {
            $path = Join-Path $root $_
            Set-Content -LiteralPath $path -Value '# test only'
            (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash + '|' + $_
        }) -join [char]10
    }
    It 'retains verified worker files independently of the controller' {
        $runtime = @(Open-TrayRuntime -Directory $root -Manifest $manifest)
        try {
            $runtime.Count | Should Be 2
            { [IO.File]::WriteAllText("$root\src\Watch_VpnRoutes.ps1", 'changed') } | Should Throw
        } finally { foreach ($handle in $runtime) { $handle.Dispose() } }
    }
    It 'rejects modified files and releases partial locks' {
        Set-Content -LiteralPath "$root\src\Watch_VpnRoutes.ps1" -Value '# changed'
        { Open-TrayRuntime -Directory $root -Manifest $manifest } | Should Throw
        [IO.File]::WriteAllText("$root\bin\openconnect.exe", 'released')
    }
    It 'refuses missing runtime information before a login' {
        { Open-TrayRuntime -Directory $root -Manifest '' } | Should Throw
    }
}

Describe 'VPN route guard handoff' {
    function Start-Process {
        param($FilePath,$ArgumentList,$WindowStyle,[switch]$PassThru)
        $ArgumentList -join ' '
    }

    It 'passes the client identity and only baseline routes with the newly assigned next hop' {
        $baseline = @(
            [pscustomobject]@{InterfaceIndex=42; DestinationPrefix='198.51.100.0/24'; NextHop='192.0.2.9'}
            [pscustomobject]@{InterfaceIndex=42; DestinationPrefix='203.0.113.0/24'; NextHop='192.0.2.8'}
        )
        $command = Start-VpnRouteGuard -OpenConnectId 123 -TunnelAddress '192.0.2.9' -ClientTicks 123456789012345678 -Baseline $baseline
        $command | Should Match '-ClientTicks 123456789012345678'
        $command | Should Match '-ExistingRoutes 42/198.51.100.0/24'
        $command | Should Not Match '203.0.113'
    }
}

Describe 'AutoVPN_Service offline login safety' {
    # A local byte sink, never the actual VPN executable. No network APIs.
    $stub = Join-Path $TestDrive 'stdin-probe.exe'
    Add-Type -OutputAssembly $stub -OutputType ConsoleApplication -TypeDefinition @'
using System;
using System.IO;
using System.Threading;
class StdinProbe {
    static void Main(string[] args) {
        var data = new MemoryStream();
        Console.OpenStandardInput().CopyTo(data);
        Console.WriteLine(BitConverter.ToString(data.ToArray()));
        switch (args[args.Length - 1]) {
            case "late.invalid":
                Thread.Sleep(3200);
                Console.Error.WriteLine("Unexpected 512 result from server");
                break;
            case "connected.invalid":
            case "rejected.invalid":
                Console.Error.WriteLine("Session authentication will expire at Wed Apr  1 12:00:00 2026");
                Console.Error.WriteLine("Session authentication will expire at unexpected payload");
                Console.Error.WriteLine("Configured as 192.0.2.1, with SSL connected");
                if (args[args.Length - 1] == "rejected.invalid")
                    Console.Error.WriteLine("Failed to complete authentication");
                break;
            case "timeout.invalid":
                Thread.Sleep(10000);
                break;
        }
    }
}
'@
    $secret = ConvertTo-SecureString 'Az9!&$' -AsPlainText -Force
    $dummy = [pscredential]::new('dummy', $secret)

    BeforeEach {
        Mock New-VpnServiceMutex { [Threading.Mutex]::new($false) }
        Mock Write-Log {}
        Mock Show-StatusWindow {}
        Mock Start-VpnRouteGuard {}
        Mock Get-VpnRouteBaseline { @() }
        Mock Get-Process { @() }
    }

    It 'writes one UTF-8 line without a BOM and restores the original console encoding' {
        $old = [Console]::InputEncoding
        try {
            [Console]::InputEncoding = [Text.Encoding]::UTF8
            $p = (Start-OpenConnect $stub dummy offline.invalid).Process
            [Console]::InputEncoding.GetPreamble().Length | Should Be 3
            Send-PasswordToProcess $p $secret
            $p.WaitForExit(3000) | Should Be $true
            $p.StandardOutput.ReadLine() | Should Be '41-7A-39-21-26-24-0D-0A'
        } finally {
            [Console]::InputEncoding = $old
            if ($p) { $p.Dispose() }
        }
    }

    It 'restores encoding when the child cannot start' {
        $before = [Console]::InputEncoding
        { Start-OpenConnect (Join-Path $TestDrive 'missing.exe') dummy offline.invalid } | Should Throw
        [Console]::InputEncoding.CodePage | Should Be $before.CodePage
        [Console]::InputEncoding.GetPreamble().Length | Should Be $before.GetPreamble().Length
    }

    It 'rejects additional password lines' {
        $multiple = ConvertTo-SecureString ("one" + [char]10 + "two") -AsPlainText -Force
        $p = (Start-OpenConnect $stub dummy offline.invalid).Process
        try {
            { Send-PasswordToProcess $p $multiple } | Should Throw
            $p.StandardInput.Close()
            $p.StandardOutput.ReadLine() | Should Be ''
        } finally { $p.Dispose() }
    }

    It 'does not infer success from three seconds of process lifetime' {
        Monitor-OpenConnect $stub $dummy late.invalid '' | Should Be $false
        Assert-MockCalled Show-StatusWindow -Times 0 -Exactly -Scope It
        Assert-MockCalled Write-Log -ParameterFilter { $Message -match 'Authentication failed' } -Times 1 -Scope It
    }

    It 'never retries an unknown exit even with exit code zero' {
        Monitor-OpenConnect $stub $dummy unknown.invalid '' | Should Be $false
    }

    It 'accepts a confirmed tunnel after the stability window' {
        $p = (Start-OpenConnect $stub dummy connected.invalid).Process
        try {
            Send-PasswordToProcess $p $secret
            Wait-VpnSession $p '' -StableSeconds 0 | Should Be $true
        } finally { $p.Dispose() }
        Assert-MockCalled Show-StatusWindow -Times 1 -Exactly -Scope It
        Assert-MockCalled Write-Log -Times 1 -Exactly -Scope It -ParameterFilter { $Message -eq 'Session authentication will expire at Wed Apr  1 12:00:00 2026' }
        Assert-MockCalled Write-Log -Times 0 -Exactly -Scope It -ParameterFilter { $Message -like '*unexpected payload*' }
        Assert-MockCalled Start-VpnRouteGuard -Times 1 -Exactly -Scope It -ParameterFilter { "$TunnelAddress" -eq '192.0.2.1' }
    }

    It 'disables reconnect on route guard failure even after a stable connection' {
        Mock Start-VpnRouteGuard { throw 'simulated route check failure' }
        $p = (Start-OpenConnect $stub dummy connected.invalid).Process
        try {
            Send-PasswordToProcess $p $secret
            Wait-VpnSession $p '' -StableSeconds 0 | Should Be $false
        } finally { $p.Dispose() }
    }

    It 'disables reconnect when the route guard returns a readiness timeout' {
        Mock Start-VpnRouteGuard {
            $guard = [pscustomobject]@{ ExitCode = 1 }
            $guard | Add-Member ScriptMethod WaitForExit { param($milliseconds) return $true }
            $guard | Add-Member ScriptMethod Dispose {}
            return $guard
        }
        $p = (Start-OpenConnect $stub dummy connected.invalid).Process
        try {
            Send-PasswordToProcess $p $secret
            Wait-VpnSession $p '' -StableSeconds 0 | Should Be $false
        } finally { $p.Dispose() }
        Assert-MockCalled Start-VpnRouteGuard -Times 1 -Exactly -Scope It
    }

    It 'does not relaunch a tunnel that immediately crashes' {
        Monitor-OpenConnect $stub $dummy connected.invalid '' | Should Be $false
    }

    It 'treats authentication failure as terminal even after a connection marker' {
        $p = (Start-OpenConnect $stub dummy rejected.invalid).Process
        try {
            Send-PasswordToProcess $p $secret
            Wait-VpnSession $p '' -StableSeconds 0 | Should Be $false
        } finally { $p.Dispose() }
        Assert-MockCalled Write-Log -ParameterFilter { $Message -match 'Authentication failed' } -Times 1 -Scope It
    }

    It 'stops waiting when the initial login times out' {
        $p = (Start-OpenConnect $stub dummy timeout.invalid).Process
        try {
            Send-PasswordToProcess $p $secret
            Wait-VpnSession $p '' -TimeoutSeconds 1 | Should Be $false
            Assert-MockCalled Write-Log -ParameterFilter { $Message -match 'timed out' } -Times 1 -Scope It
        } finally {
            if (-not $p.HasExited) { $p.Kill() }
            $p.Dispose()
        }
    }

    It 'does not start a client when previous cleanup cannot be verified' {
        Mock Get-VpnRouteBaseline { throw 'unfinished cleanup' }
        Mock Start-OpenConnect { throw 'unexpected login' }
        Monitor-OpenConnect $stub $dummy offline.invalid '' | Should Be $false
        Assert-MockCalled Start-OpenConnect -Times 0 -Exactly -Scope It
        Assert-MockCalled Get-VpnRouteBaseline -Times 1 -Exactly -Scope It
    }

    It 'does not start another process when OpenConnect is running' {
        Mock Get-Process { 'running' }
        Mock Start-OpenConnect { throw 'unexpected launch' }
        Monitor-OpenConnect $stub $dummy offline.invalid '' | Should Be $false
        Assert-MockCalled Start-OpenConnect -Times 0 -Exactly -Scope It
    }

    It 'stops the service after one unsuccessful login and removes the PID' {
        $PidFile = Join-Path $TestDrive 'offline.pid'
        $WorkDir = $TestDrive
        $OpenConnectExe = $stub
        $Server = 'offline.invalid'
        Mock Get-CredentialData { @{ Credential = $dummy } }
        Mock Monitor-OpenConnect { return $false }
        Mock Start-Sleep { throw 'unexpected retry' }
        Push-Location
        try { Start-VpnService } finally { Pop-Location }
        Assert-MockCalled Monitor-OpenConnect -Times 1 -Exactly -Scope It
        Test-Path $PidFile | Should Be $false
    }

    It 'stops after the first failed reconnect following a stable session' {
        $PidFile = Join-Path $TestDrive 'reconnect.pid'
        $WorkDir = $TestDrive
        $OpenConnectExe = $stub
        $Server = 'offline.invalid'
        $outcomes = [Collections.Queue]::new()
        $outcomes.Enqueue($true)
        $outcomes.Enqueue($false)
        Mock Get-CredentialData { @{ Credential = $dummy } }
        Mock Monitor-OpenConnect { $outcomes.Dequeue() }
        Mock Start-Sleep {}
        Push-Location
        try { Start-VpnService } finally { Pop-Location }
        Assert-MockCalled Monitor-OpenConnect -Times 2 -Exactly -Scope It
        Assert-MockCalled Start-Sleep -Times 1 -Exactly -Scope It
        Test-Path $PidFile | Should Be $false
    }
}
