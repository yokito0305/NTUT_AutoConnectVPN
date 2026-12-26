$repoRoot = Split-Path -Parent $PSScriptRoot
$libPath = Join-Path $repoRoot 'src/lib/vpn_common.ps1'
. $libPath

Describe 'vpn_common helpers' {
    It 'writes timestamped lines to the specified log file' {
        $logPath = Join-Path $TestDrive 'vpn_history.log'
        $env:LOGFILE = $logPath

        Write-Log -Message 'hello world' -LogPath $logPath

        $content = Get-Content -Path $logPath -Raw
        $content | Should Match 'hello world'
        $content | Should Match '\d{4}-\d{2}-\d{2}'
    }

    It 'converts secure strings back to plaintext' {
        $secure = ConvertTo-SecureString -String 'p@ssw0rd' -AsPlainText -Force

        $plain = SecureStringToPlainText $secure

        $plain | Should Be 'p@ssw0rd'
    }
}

Describe 'Service log rotation' {
    BeforeEach {
        $active = Join-Path $TestDrive 'custom.name.log'
        $previous = Join-Path $TestDrive 'custom.name.previous.log'
    }

    It 'does not create anything until the first log message' {
        Invoke-VpnLogRotation -LogPath $active
        (Test-Path -LiteralPath $active) | Should Be $false
        (Test-Path -LiteralPath $previous) | Should Be $false
    }

    It 'leaves exactly 1 MiB alone and only appends during a session' {
        [IO.File]::WriteAllBytes($active, [byte[]]::new(1MB))
        $digest = (Get-FileHash -LiteralPath $active).Hash
        Invoke-VpnLogRotation -LogPath $active
        (Get-FileHash -LiteralPath $active).Hash | Should Be $digest
        Write-Log 'first addition' -LogPath $active
        Write-Log 'next addition' -LogPath $active
        (Test-Path -LiteralPath $previous) | Should Be $false
        [Text.Encoding]::UTF8.GetString([IO.File]::ReadAllBytes($active)).Substring(1MB) | Should Match '(?s)first addition.+next addition'
    }

    It 'moves an oversized log byte for byte and keeps just one previous generation' {
        [IO.File]::WriteAllBytes($active, [byte[]]::new(1MB + 1))
        $digest = (Get-FileHash -LiteralPath $active).Hash
        Invoke-VpnLogRotation -LogPath $active
        (Get-FileHash -LiteralPath $previous).Hash | Should Be $digest
        (Test-Path -LiteralPath $active) | Should Be $false
        Write-Log 'new session' -LogPath $active
        (Get-Content -LiteralPath $active -Raw) | Should Match 'new session'
        [IO.File]::AppendAllText($active, ('x' * 1MB))
        $digest = (Get-FileHash -LiteralPath $active).Hash
        Invoke-VpnLogRotation -LogPath $active
        (Get-FileHash -LiteralPath $previous).Hash | Should Be $digest
        (Test-Path -LiteralPath $active) | Should Be $false
        @(Get-ChildItem -LiteralPath $TestDrive -Filter 'custom.name*').Count | Should Be 1
    }

    It 'preserves both files and allows new entries if the archive is locked' {
        [IO.File]::WriteAllText($active, ('A' * (1MB + 1)))
        [IO.File]::WriteAllText($previous, 'first generation')
        $locked = [IO.File]::Open($previous, 'Open', 'Read', 'None')
        try {
            Invoke-VpnLogRotation -LogPath $active 3>$null
            (Get-Item -LiteralPath $active).Length | Should Be (1MB + 1)
            Write-Log 'still running' -LogPath $active
        } finally { $locked.Dispose() }
        [IO.File]::ReadAllText($previous) | Should Be 'first generation'
        [IO.File]::ReadAllText($active).Substring(1MB) | Should Match 'still running'
    }
}
