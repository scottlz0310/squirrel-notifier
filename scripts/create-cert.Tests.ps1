BeforeAll {
    $script:ScriptPath = Join-Path $PSScriptRoot 'create-cert.ps1'
    . (Join-Path $PSScriptRoot 'Remove-CertificateWithKey.ps1')
    # Windows だけにあるコマンドと外部 CLI は、試験で差し替える。
    function New-SelfSignedCertificate {
        param($Type, $Subject, $FriendlyName, $KeyUsage, $KeyAlgorithm, $KeyLength, $HashAlgorithm, $NotAfter, $CertStoreLocation, $KeyExportPolicy, $TextExtension)
    }
    function Export-Certificate { param($Cert, $FilePath, [switch]$Force) }
    function gh {
        [CmdletBinding(PositionalBinding = $false)]
        param([Parameter(ValueFromPipeline)]$InputValue, [Parameter(ValueFromRemainingArguments)][string[]]$Arguments)
        process { }
    }
}

AfterAll {
    Remove-Variable -Scope Global -Name SigningTest -ErrorAction SilentlyContinue
}

Describe 'MSIX の署名証明書の準備' {
    BeforeEach {
        $script:Cer = Join-Path $TestDrive ('signing ' + [guid]::NewGuid()) 'signing.cer'
        $global:SigningTest = @{
            Environments = @('release'); Custom = 'true'; Branches = @(); Secrets = @(); Fail = ''
            Calls = [System.Collections.Generic.List[string]]::new()
            Stored = @{}; Removed = [System.Collections.Generic.List[string]]::new(); Certificate = $null
        }
        Mock gh {
            $state = $global:SigningTest
            $line = $Arguments -join ' '
            $state.Calls.Add($line)
            $global:LASTEXITCODE = 0
            if ($state.Fail -and $line -like $state.Fail) { $global:LASTEXITCODE = 1; return }
            if ($line -like 'repo view*') { return 'owner/repo' }
            if ($line -like 'secret set *') { $state.Stored[$Arguments[2]] = $InputValue; return }
            if ($line -like 'secret list*') { return $state.Secrets }
            if ($line -like 'api repos/*/environments --jq*') { return $state.Environments }
            if ($line -like 'api repos/*/deployment-branch-policies --jq*') { return $state.Branches }
            if ($line -like 'api repos/*/environments/msix-signing --jq*') { return $state.Custom }
        }
        Mock New-SelfSignedCertificate {
            $certificate = [pscustomobject]@{ Thumbprint = 'ABC123'; NotAfter = $NotAfter; Subject = $Subject; Password = $null }
            $certificate | Add-Member -MemberType ScriptMethod -Name Export -Value {
                param($type, $password)
                $this.Password = $password
                [byte[]](1, 2, 3)
            }
            $global:SigningTest.Certificate = $certificate
            $certificate
        }
        Mock Export-Certificate { Set-Content -LiteralPath $FilePath -Value 'public certificate' }
        Mock Remove-CertificateWithKey { $global:SigningTest.Removed.Add($Thumbprint) }
    }

    It '件名を Publisher にした 3 年の末端証明書を作り、secret と公開証明書を用意して鍵を消す' {
        $before = Get-Date

        $output = & $script:ScriptPath -CertificatePath $script:Cer 6>&1 | Out-String

        $state = $global:SigningTest
        [xml]$manifest = Get-Content -LiteralPath (Join-Path $PSScriptRoot '../winui3/SquirrelNotifier.Msix/AppxManifest.xml') -Raw
        Should -Invoke New-SelfSignedCertificate -Times 1 -Exactly -ParameterFilter {
            $Subject -ceq $manifest.Package.Identity.Publisher -and
            $TextExtension -contains '2.5.29.37={text}1.3.6.1.5.5.7.3.3' -and $TextExtension -contains '2.5.29.19={text}' -and
            $NotAfter -ge $before.AddYears(3) -and $NotAfter -le (Get-Date).AddYears(3)
        }
        $state.Stored['MSIX_SIGNING_PFX'] | Should -Be ([Convert]::ToBase64String([byte[]](1, 2, 3)))
        $state.Stored['MSIX_SIGNING_PASSWORD'] | Should -Be $state.Certificate.Password
        [Convert]::FromBase64String($state.Certificate.Password).Length | Should -Be 32
        Get-Content -LiteralPath $script:Cer | Should -Be 'public certificate'
        $state.Removed | Should -Be @('ABC123')
        $state.Calls | Should -Contain 'api --method PUT repos/owner/repo/environments/msix-signing -F deployment_branch_policy[protected_branches]=false -F deployment_branch_policy[custom_branch_policies]=true'
        $state.Calls | Should -Contain 'api --method POST repos/owner/repo/environments/msix-signing/deployment-branch-policies -f name=main -f type=branch'
        # 秘密の値は、引数にも画面にも出さない
        ($state.Calls -join "`n") | Should -Not -BeLike "*$($state.Certificate.Password)*"
        $output | Should -Not -BeLike "*$($state.Certificate.Password)*"
        $output | Should -Not -BeLike "*$($state.Stored['MSIX_SIGNING_PFX'])*"
    }

    It '制限済みの Environment は作り直さない' {
        $global:SigningTest.Environments = @('release', 'msix-signing')
        $global:SigningTest.Branches = @('main')

        & $script:ScriptPath -Repository 'owner/repo' -CertificatePath $script:Cer 6> $null

        @($global:SigningTest.Calls | Where-Object { $_ -like 'api --method*' }) | Should -BeNullOrEmpty
        $global:SigningTest.Stored.Count | Should -Be 2
    }

    It '鍵を作る前に、安全でない状態を拒否する: <Case>' -ForEach @(
        @{ Case = 'ブランチを限定していない'; Custom = 'null'; Branches = @(); Secrets = @(); Message = '*ブランチを限定していません*' }
        @{ Case = '他のブランチから使える'; Custom = 'true'; Branches = @('main', 'dev'); Secrets = @(); Message = '*以外からも使えます: dev*' }
        @{ Case = 'secret が既にある'; Custom = 'true'; Branches = @('main'); Secrets = @('MSIX_SIGNING_PFX'); Message = '*既に登録されています*' }
    ) {
        $global:SigningTest.Environments = @('msix-signing')
        $global:SigningTest.Custom = $Custom
        $global:SigningTest.Branches = $Branches
        $global:SigningTest.Secrets = $Secrets

        { & $script:ScriptPath -CertificatePath $script:Cer } | Should -Throw $Message
        Should -Invoke New-SelfSignedCertificate -Times 0 -Exactly
        $global:SigningTest.Stored.Count | Should -Be 0
    }

    It '公開証明書があれば -Force なしでは何もしない' {
        New-Item -ItemType Directory -Path (Split-Path -Parent $script:Cer) | Out-Null
        Set-Content -LiteralPath $script:Cer -Value 'old'

        { & $script:ScriptPath -CertificatePath $script:Cer } | Should -Throw '*公開証明書が既にあります*'
        Should -Invoke gh -Times 0 -Exactly
        Get-Content -LiteralPath $script:Cer | Should -Be 'old'
    }

    It '-Force は既存の証明書と secret を置き換える' {
        New-Item -ItemType Directory -Path (Split-Path -Parent $script:Cer) | Out-Null
        Set-Content -LiteralPath $script:Cer -Value 'old'
        $global:SigningTest.Environments = @('msix-signing')
        $global:SigningTest.Branches = @('main')
        $global:SigningTest.Secrets = @('MSIX_SIGNING_PFX', 'MSIX_SIGNING_PASSWORD')

        & $script:ScriptPath -CertificatePath $script:Cer -Force 6> $null

        Get-Content -LiteralPath $script:Cer | Should -Be 'public certificate'
        $global:SigningTest.Stored.Count | Should -Be 2
    }

    It 'secret の登録に失敗したら公開証明書を書き出さず、鍵を消す: <Name>' -ForEach @(
        @{ Name = 'MSIX_SIGNING_PFX' }
        @{ Name = 'MSIX_SIGNING_PASSWORD' }
    ) {
        $global:SigningTest.Fail = "secret set $Name *"

        { & $script:ScriptPath -CertificatePath $script:Cer } | Should -Throw "*secret を登録できません: $Name*"
        Test-Path -LiteralPath $script:Cer | Should -BeFalse
        $global:SigningTest.Removed | Should -Be @('ABC123')
    }

    It 'gh の失敗を伝え、鍵を作らない: <Pattern>' -ForEach @(
        @{ Pattern = 'repo view*'; Message = '*リポジトリを特定できません*' }
        @{ Pattern = 'api repos/*/environments --jq*'; Message = '*Environment の一覧を取得できません*' }
        @{ Pattern = 'api --method PUT*'; Message = '*Environment を作成できません*' }
        @{ Pattern = 'api --method POST*'; Message = '*ブランチの制限を追加できません*' }
        @{ Pattern = 'secret list*'; Message = '*secret の一覧を取得できません*' }
    ) {
        $global:SigningTest.Fail = $Pattern

        { & $script:ScriptPath -CertificatePath $script:Cer } | Should -Throw $Message
        Should -Invoke New-SelfSignedCertificate -Times 0 -Exactly
    }
}
