$repoRoot = Split-Path -Parent $PSScriptRoot
. (Join-Path $repoRoot 'src/Set_VPN_Credential.ps1')

Describe 'Local credential setup' {
    It 'saves an encrypted dummy password without starting a process' {
        Mock Start-Process { throw 'Unexpected process' }
        $path = Join-Path $TestDrive 'fake.xml'
        $password = ConvertTo-SecureString 'test-only!' -AsPlainText -Force
        Save-VpnCredential -Path $path -Credential ([pscredential]::new('dummy', $password))
        (Import-Clixml $path).GetNetworkCredential().Password | Should Be 'test-only!'
        (Get-Content $path -Raw) | Should Not Match 'test-only!'
        Assert-MockCalled Start-Process -Exactly -Times 0
    }

    It 'rejects a malformed username before writing' {
        $path = Join-Path $TestDrive 'bad.xml'
        $password = ConvertTo-SecureString 'dummy' -AsPlainText -Force
        { Save-VpnCredential -Path $path -Credential ([pscredential]::new('bad name', $password)) } | Should Throw
        Test-Path $path | Should Be $false
    }

    It 'contains no online authentication or retry loop' {
        $source = Get-Content (Join-Path $repoRoot 'src/Set_VPN_Credential.ps1') -Raw
        $source | Should Not Match 'OpenConnect|--authenticate|while\s*\(|Start-Process'
        $source | Should Match 'Read-Host .* -AsSecureString'
    }
}
