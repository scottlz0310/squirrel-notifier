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
        $script:Directory = Join-Path $TestDrive ('signing ' + [guid]::NewGuid())
        $script:Cer = Join-Path $script:Directory 'signing.cer'
        $global:SigningTest = @{
            Exists = $false; Custom = 'true'; Policies = @(); Secrets = @(); Fail = ''
            PoliciesAfterCertificate = $null
            StartDuringRegistration = $false; Nested = ''; ScriptPath = ''; CertificatePath = ''
            Calls = [System.Collections.Generic.List[string]]::new()
            Stored = @{}; Removed = [System.Collections.Generic.List[string]]::new(); Certificate = $null
        }
        Mock gh {
            $state = $global:SigningTest
            $line = $Arguments -join ' '
            $state.Calls.Add($line)
            $global:LASTEXITCODE = 0
            if ($state.Fail -and $line -like $state.Fail) { $global:LASTEXITCODE = 1; return 'gh: Server Error (HTTP 500)' }
            if ($line -like 'repo view*') { return 'owner/repo' }
            if ($line -like 'secret set *') {
                $state.Stored[$Arguments[2]] = $InputValue
                # 登録の直後に、別の実行が始まる順序を再現する
                if ($state.StartDuringRegistration) {
                    $state.StartDuringRegistration = $false
                    try { & $state.ScriptPath -CertificatePath $state.CertificatePath -Force 6> $null }
                    catch { $state.Nested = $_.Exception.Message }
                    $global:LASTEXITCODE = 0
                }
                return
            }
            if ($line -like 'secret list*') { return $state.Secrets }
            if ($line -like 'api --method PUT*') { $state.Exists = $true; $state.Custom = 'true'; return }
            if ($line -like 'api --method POST*') { $state.Policies = @("branch`tmain"); return }
            if ($line -like 'api --paginate repos/*/deployment-branch-policies --jq*') { return $state.Policies }
            if ($line -like 'api repos/*/environments/* --jq*') {
                if (-not $state.Exists) { $global:LASTEXITCODE = 1; return 'gh: Not Found (HTTP 404)' }
                return $state.Custom
            }
        }
        Mock New-SelfSignedCertificate {
            $certificate = [pscustomobject]@{ Thumbprint = 'ABC123'; NotAfter = $NotAfter; Subject = $Subject }
            $certificate | Add-Member -MemberType ScriptMethod -Name Export -Value { param($type) [byte[]](1, 2, 3) }
            $global:SigningTest.Certificate = $certificate
            if ($null -ne $global:SigningTest.PoliciesAfterCertificate) {
                $global:SigningTest.Policies = $global:SigningTest.PoliciesAfterCertificate
            }
            $certificate
        }
        Mock Export-Certificate { Set-Content -LiteralPath $FilePath -Value 'public certificate' }
        Mock Remove-CertificateWithKey { $global:SigningTest.Removed.Add($Thumbprint) }

        # 既に用意された状態から更新する場合
        function Set-ExistingSetup {
            $global:SigningTest.Exists = $true
            $global:SigningTest.Policies = @("branch`tmain")
            $global:SigningTest.Secrets = @('MSIX_SIGNING_PFX')
            New-Item -ItemType Directory -Path $script:Directory | Out-Null
            Set-Content -LiteralPath $script:Cer -Value 'old'
        }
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
        # 鍵の組が食い違わないよう、登録する secret は 1 つだけ
        @($state.Stored.Keys) | Should -Be @('MSIX_SIGNING_PFX')
        $state.Stored['MSIX_SIGNING_PFX'] | Should -Be ([Convert]::ToBase64String([byte[]](1, 2, 3)))
        Get-Content -LiteralPath $script:Cer | Should -Be 'public certificate'
        @(Get-ChildItem -LiteralPath $script:Directory).Count | Should -Be 1
        $state.Removed | Should -Be @('ABC123')
        $state.Calls | Should -Contain 'api --method PUT repos/owner/repo/environments/msix-signing -F deployment_branch_policy[protected_branches]=false -F deployment_branch_policy[custom_branch_policies]=true'
        $state.Calls | Should -Contain 'api --method POST repos/owner/repo/environments/msix-signing/deployment-branch-policies -f name=main -f type=branch'
        # 秘密の値は、引数にも画面にも出さない
        ($state.Calls -join "`n") | Should -Not -BeLike "*$($state.Stored['MSIX_SIGNING_PFX'])*"
        $output | Should -Not -BeLike "*$($state.Stored['MSIX_SIGNING_PFX'])*"
    }

    It '制限済みの Environment は変更せず、名前を指定して調べる' {
        $global:SigningTest.Exists = $true
        $global:SigningTest.Policies = @("branch`tmain")

        & $script:ScriptPath -Repository 'owner/repo' -CertificatePath $script:Cer 6> $null

        @($global:SigningTest.Calls | Where-Object { $_ -like 'api --method*' }) | Should -BeNullOrEmpty
        $global:SigningTest.Calls | Should -Contain 'api repos/owner/repo/environments/msix-signing --jq .deployment_branch_policy.custom_branch_policies'
        @($global:SigningTest.Calls | Where-Object { $_ -like 'api --paginate *deployment-branch-policies*' }).Count | Should -Be 2
        $global:SigningTest.Stored.Count | Should -Be 1
    }

    It '鍵を作る前に、意図と違う状態を変更せずに拒否する: <Case>' -ForEach @(
        @{ Case = 'ブランチを限定していない'; Custom = 'null'; Policies = @(); Secrets = @(); Message = '*ブランチを限定していません*' }
        @{ Case = '保護ブランチの設定'; Custom = 'false'; Policies = @(); Secrets = @(); Message = '*ブランチを限定していません*' }
        @{ Case = '他のブランチから使える'; Custom = 'true'; Policies = @("branch`tmain", "branch`tdev"); Secrets = @(); Message = '*以外の規則を持っています: branch dev*' }
        @{ Case = 'main という名前のタグの規則'; Custom = 'true'; Policies = @("tag`tmain"); Secrets = @(); Message = '*以外の規則を持っています: tag main*' }
        @{ Case = '後ろのページのタグの規則'; Custom = 'true'; Policies = @("branch`tmain", "tag`tv*"); Secrets = @(); Message = '*以外の規則を持っています: tag v*' }
        @{ Case = 'secret が既にある'; Custom = 'true'; Policies = @("branch`tmain"); Secrets = @('MSIX_SIGNING_PFX'); Message = '*既に登録されています*' }
    ) {
        $global:SigningTest.Exists = $true
        $global:SigningTest.Custom = $Custom
        $global:SigningTest.Policies = $Policies
        $global:SigningTest.Secrets = $Secrets

        { & $script:ScriptPath -CertificatePath $script:Cer } | Should -Throw $Message
        Should -Invoke New-SelfSignedCertificate -Times 0 -Exactly
        @($global:SigningTest.Calls | Where-Object { $_ -like 'api --method*' }) | Should -BeNullOrEmpty
        $global:SigningTest.Stored.Count | Should -Be 0
    }

    It '登録先の Environment とブランチは引数で変えられない: <Name>' -ForEach @(
        @{ Name = 'Environment' }
        @{ Name = 'Branch' }
    ) {
        (Get-Command $script:ScriptPath).Parameters.Keys | Should -Not -Contain $Name
    }

    It '切り替えの途中に同じ出力先で始まった実行は、何も変えずに停止する' {
        Set-ExistingSetup
        $global:SigningTest.ScriptPath = $script:ScriptPath
        $global:SigningTest.CertificatePath = $script:Cer
        $global:SigningTest.StartDuringRegistration = $true

        & $script:ScriptPath -CertificatePath $script:Cer -Force 6> $null

        $global:SigningTest.Nested | Should -BeLike '*別の実行があります*'
        Should -Invoke New-SelfSignedCertificate -Times 1 -Exactly
        @($global:SigningTest.Calls | Where-Object { $_ -like 'secret set *' }).Count | Should -Be 1
        Get-Content -LiteralPath $script:Cer | Should -Be 'public certificate'
        # ロックは終了時に消え、次の実行を妨げない
        @(Get-ChildItem -LiteralPath $script:Directory).Count | Should -Be 1
        & $script:ScriptPath -CertificatePath $script:Cer -Force 6> $null
    }

    It '失敗した実行もロックを残さない' {
        Set-ExistingSetup
        $global:SigningTest.Fail = 'secret list*'
        { & $script:ScriptPath -CertificatePath $script:Cer -Force } | Should -Throw '*secret の一覧を取得できません*'

        $global:SigningTest.Fail = ''
        & $script:ScriptPath -CertificatePath $script:Cer -Force 6> $null
        @(Get-ChildItem -LiteralPath $script:Directory).Count | Should -Be 1
    }

    It '公開証明書があれば -Force なしでは何もしない' {
        Set-ExistingSetup

        { & $script:ScriptPath -CertificatePath $script:Cer } | Should -Throw '*公開証明書が既にあります*'
        Should -Invoke gh -Times 0 -Exactly
        Get-Content -LiteralPath $script:Cer | Should -Be 'old'
    }

    It '-Force は既存の証明書と secret を置き換える' {
        Set-ExistingSetup

        & $script:ScriptPath -CertificatePath $script:Cer -Force 6> $null

        Get-Content -LiteralPath $script:Cer | Should -Be 'public certificate'
        $global:SigningTest.Stored.Count | Should -Be 1
    }

    It '公開証明書を書き出せなければ、secret を切り替えない' {
        Set-ExistingSetup
        Mock Export-Certificate { throw '書き込めません' }

        { & $script:ScriptPath -CertificatePath $script:Cer -Force } | Should -Throw '*書き込めません*'
        $global:SigningTest.Stored.Count | Should -Be 0
        Get-Content -LiteralPath $script:Cer | Should -Be 'old'
        @(Get-ChildItem -LiteralPath $script:Directory).Count | Should -Be 1
        $global:SigningTest.Removed | Should -Be @('ABC123')
    }

    It '登録の直前に制限が変わっていれば、secret を切り替えない' {
        Set-ExistingSetup
        $global:SigningTest.PoliciesAfterCertificate = @("branch`tmain", "branch`tdev")

        { & $script:ScriptPath -CertificatePath $script:Cer -Force } | Should -Throw '*以外の規則を持っています*'
        $global:SigningTest.Stored.Count | Should -Be 0
        Get-Content -LiteralPath $script:Cer | Should -Be 'old'
        @(Get-ChildItem -LiteralPath $script:Directory).Count | Should -Be 1
        $global:SigningTest.Removed | Should -Be @('ABC123')
    }

    It '登録の直前に規則が消えていれば、secret を切り替えない' {
        Set-ExistingSetup
        $global:SigningTest.PoliciesAfterCertificate = @()

        { & $script:ScriptPath -CertificatePath $script:Cer -Force } | Should -Throw '*ブランチの規則がありません*'
        $global:SigningTest.Stored.Count | Should -Be 0
    }

    It 'secret の登録に失敗したら出力先を変えず、新しい公開証明書を残して鍵を消す' {
        Set-ExistingSetup
        $global:SigningTest.Fail = 'secret set *'

        { & $script:ScriptPath -CertificatePath $script:Cer -Force } | Should -Throw '*secret を登録できません*新しい公開証明書を残しました*'
        Get-Content -LiteralPath $script:Cer | Should -Be 'old'
        $pending = @(Get-ChildItem -LiteralPath $script:Directory -Filter 'signing.cer.new-*')
        $pending.Count | Should -Be 1
        Get-Content -LiteralPath $pending[0].FullName | Should -Be 'public certificate'
        $global:SigningTest.Removed | Should -Be @('ABC123')
    }

    It '出力先を置き換えられなければ、新しい公開証明書の場所を伝える' {
        $global:SigningTest.Exists = $true
        $global:SigningTest.Policies = @("branch`tmain")
        # 出力先がディレクトリのため、置き換えに失敗する
        New-Item -ItemType Directory -Path $script:Cer -Force | Out-Null

        { & $script:ScriptPath -CertificatePath $script:Cer -Force } | Should -Throw '*新しい公開証明書を残しました*'
        $global:SigningTest.Stored.Count | Should -Be 1
        @(Get-ChildItem -LiteralPath $script:Directory -Filter 'signing.cer.new-*').Count | Should -Be 1
        $global:SigningTest.Removed | Should -Be @('ABC123')
    }

    It 'gh の失敗を伝え、鍵を作らない: <Pattern>' -ForEach @(
        @{ Pattern = 'repo view*'; Message = '*リポジトリを特定できません*' }
        @{ Pattern = 'api repos/*/environments/msix-signing --jq*'; Message = '*Environment を取得できません*' }
        @{ Pattern = 'api --method PUT*'; Message = '*Environment を作成できません*' }
        @{ Pattern = 'api --paginate*'; Message = '*ブランチの制限を取得できません*' }
        @{ Pattern = 'api --method POST*'; Message = '*ブランチの制限を追加できません*' }
        @{ Pattern = 'secret list*'; Message = '*secret の一覧を取得できません*' }
    ) {
        $global:SigningTest.Fail = $Pattern

        { & $script:ScriptPath -CertificatePath $script:Cer } | Should -Throw $Message
        Should -Invoke New-SelfSignedCertificate -Times 0 -Exactly
    }

    It 'Environment の取得が 404 以外で失敗したら、応答を添えて停止し、作成を試みない' {
        $global:SigningTest.Fail = 'api repos/*/environments/msix-signing --jq*'

        { & $script:ScriptPath -CertificatePath $script:Cer } | Should -Throw '*Environment を取得できません*HTTP 500*'
        @($global:SigningTest.Calls | Where-Object { $_ -like 'api --method*' }) | Should -BeNullOrEmpty
    }
}
