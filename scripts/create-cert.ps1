<#
.SYNOPSIS
    MSIX の署名に使う自己署名証明書を作り、秘密鍵を GitHub の Environment の secret に登録します（#569）。

.DESCRIPTION
    公開の workflow が MSIX に署名するための準備です。署名鍵を管理する人が、手元の Windows で実行します。
    管理者権限は要りません。

    1. main ブランチからだけ使える GitHub の Environment msix-signing を用意します。
    2. 件名がマニフェストの Publisher と一致する、コード署名用の証明書（CA ではない）を作ります。
    3. 公開証明書（.cer）を、出力先と同じ場所の一時ファイルに書き出します。
    4. Environment の制限を確かめ直してから、秘密鍵を含む PFX を gh の標準入力で secret
       MSIX_SIGNING_PFX（Base64）に登録します。ファイルには書き出さず、画面にも表示しません。
    5. 一時ファイルを公開証明書の出力先へ置き換えます。コミットして、利用する各マシンで信頼登録します。
    6. このマシンの証明書ストアから、作った証明書を秘密鍵ごと削除します。

    署名の鍵は secret 1 つだけです。更新は 1 回の登録で切り替わります。同じ出力先に対する実行は、
    出力先の隣のロックファイルで 1 つに限ります（別の実行があれば、何も変えずに停止します）。
    PFX にはパスワードを付けません（鍵と同じ場所に置くパスワードは守りを増やさないため）。

.PARAMETER Repository
    secret を登録するリポジトリ（owner/repo）。省略すると、現在のディレクトリのリポジトリです。

.PARAMETER ValidYears
    証明書の有効年数。

.PARAMETER CertificatePath
    公開証明書の出力先。

.PARAMETER Force
    既存の証明書と secret を新しいものに置き換えます（更新）。置き換えた後に署名した版は、
    各マシンで新しい公開証明書を信頼登録するまで導入できません。

.EXAMPLE
    ./scripts/create-cert.ps1
#>
#Requires -Version 7.4
[CmdletBinding()]
param(
    [string]$Repository,
    [ValidateRange(1, 10)][int]$ValidYears = 3,
    [string]$CertificatePath,
    [switch]$Force
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'Remove-CertificateWithKey.ps1')

$msixRoot = Join-Path $PSScriptRoot '..' 'winui3' 'SquirrelNotifier.Msix'
if (-not $CertificatePath) { $CertificatePath = Join-Path $msixRoot 'SquirrelNotifier-signing.cer' }
$CertificatePath = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($CertificatePath)

# 公開の workflow が使う場所。ブランチの指定はパターンとして解釈されるため、引数にしない。
$environmentName = 'msix-signing'
$branchName = 'main'
$secretName = 'MSIX_SIGNING_PFX'

function Invoke-Gh([string[]]$Arguments, [string]$Failure) {
    $global:LASTEXITCODE = 0
    $output = gh @Arguments
    if ($global:LASTEXITCODE -ne 0) { throw "$Failure（gh の終了コード $global:LASTEXITCODE）" }
    return $output
}

# Environment の名前は大文字と小文字を区別しないため、一覧ではなく名前を指定して取得する。
function Get-EnvironmentRestriction {
    $global:LASTEXITCODE = 0
    $output = gh api $environmentPath --jq '.deployment_branch_policy.custom_branch_policies' 2>&1
    if ($global:LASTEXITCODE -eq 0) { return "$output".Trim() }
    if ("$output" -match 'HTTP 404') { return $null }
    # 権限不足（HTTP 403）などを見分けられるように、gh の応答を添える。
    throw "Environment を取得できません: $environmentName（gh の終了コード $global:LASTEXITCODE）`n$($output -join "`n")"
}

# 許可の規則を全ページ読み、「種類 名前」の一覧にする。タグ用の規則はブランチの制限ではない。
function Get-DeploymentPolicies {
    return @(Invoke-Gh @('api', '--paginate', "$environmentPath/deployment-branch-policies",
            '--jq', '.branch_policies[] | [.type, .name] | @tsv') 'ブランチの制限を取得できません')
}

function Assert-NoOtherPolicies([string[]]$Policies) {
    $others = @($Policies | Where-Object { $_ -cne "branch`t$branchName" })
    if ($others.Count -ne 0) {
        throw "Environment '$environmentName' は '$branchName' ブランチ以外の規則を持っています: $(($others -replace "`t", ' ') -join ', ')"
    }
}

function Assert-RestrictedToBranch {
    if ((Get-EnvironmentRestriction) -cne 'true') {
        throw "Environment '$environmentName' がブランチを限定していません。設定を直すか、削除してから実行してください。"
    }
    $policies = @(Get-DeploymentPolicies)
    Assert-NoOtherPolicies $policies
    if ($policies.Count -eq 0) { throw "Environment '$environmentName' に '$branchName' ブランチの規則がありません。" }
}

# 同じ出力先の切り替えが重なると、secret と公開証明書が別の鍵になるため、実行を 1 つに限る。
New-Item -ItemType Directory -Path (Split-Path -Parent $CertificatePath) -Force | Out-Null
$lockPath = "$CertificatePath.lock"
try {
    $lock = [System.IO.FileStream]::new($lockPath, [System.IO.FileMode]::OpenOrCreate, [System.IO.FileAccess]::ReadWrite,
        [System.IO.FileShare]::None, 1, [System.IO.FileOptions]::DeleteOnClose)
}
catch [System.IO.IOException] {
    throw "同じ出力先の鍵を切り替える別の実行があります。終了してから実行し直してください: $lockPath`n$($_.Exception.Message)"
}
try {
    if ((Test-Path -LiteralPath $CertificatePath) -and -not $Force) {
        throw "公開証明書が既にあります: $CertificatePath（置き換える場合は -Force）"
    }

    [xml]$manifest = Get-Content -LiteralPath (Join-Path $msixRoot 'AppxManifest.xml') -Raw -Encoding utf8
    $publisher = $manifest.Package.Identity.Publisher

    if (-not $Repository) {
        $Repository = Invoke-Gh @('repo', 'view', '--json', 'nameWithOwner', '--jq', '.nameWithOwner') 'リポジトリを特定できません'
    }
    $environmentPath = "repos/$Repository/environments/$environmentName"

    # secret を置く前に、指定したブランチからしか使えないことを確かめる。意図と違う既存の設定は変えずに停止する。
    $restriction = Get-EnvironmentRestriction
    if ($null -eq $restriction) {
        Invoke-Gh @('api', '--method', 'PUT', $environmentPath,
            '-F', 'deployment_branch_policy[protected_branches]=false',
            '-F', 'deployment_branch_policy[custom_branch_policies]=true') "Environment を作成できません: $environmentName" | Out-Null
    }
    elseif ($restriction -cne 'true') {
        throw "Environment '$environmentName' がブランチを限定していません。設定を直すか、削除してから実行してください。"
    }
    $policies = @(Get-DeploymentPolicies)
    Assert-NoOtherPolicies $policies
    if ($policies.Count -eq 0) {
        Invoke-Gh @('api', '--method', 'POST', "$environmentPath/deployment-branch-policies",
            '-f', "name=$branchName", '-f', 'type=branch') "ブランチの制限を追加できません: $branchName" | Out-Null
    }

    $existing = @(Invoke-Gh @('secret', 'list', '--env', $environmentName, '--repo', $Repository, '--json', 'name', '--jq', '.[].name') 'secret の一覧を取得できません')
    if (-not $Force -and $secretName -in $existing) {
        throw "署名の secret が既に登録されています（置き換える場合は -Force）"
    }

    $pendingPath = "$CertificatePath.new-$([guid]::NewGuid().ToString('N'))"
    $certificate = New-SelfSignedCertificate -Type Custom -Subject $publisher -FriendlyName 'Squirrel Notifier MSIX 署名' `
        -KeyUsage DigitalSignature -KeyAlgorithm RSA -KeyLength 3072 -HashAlgorithm SHA256 `
        -NotAfter (Get-Date).AddYears($ValidYears) -CertStoreLocation 'Cert:\CurrentUser\My' -KeyExportPolicy Exportable `
        -TextExtension @('2.5.29.37={text}1.3.6.1.5.5.7.3.3', '2.5.29.19={text}')
    $registrationStarted = $false
    try {
        # 公開証明書を書き出せることを確かめてから、鍵を切り替える。
        Export-Certificate -Cert $certificate -FilePath $pendingPath | Out-Null
        $pfx = [Convert]::ToBase64String($certificate.Export([System.Security.Cryptography.X509Certificates.X509ContentType]::Pfx))

        Assert-RestrictedToBranch

        # 値は引数に置かず標準入力で渡す（プロセスの一覧やログに残さない）。
        $registrationStarted = $true
        $global:LASTEXITCODE = 0
        $pfx | gh secret set $secretName --env $environmentName --repo $Repository
        if ($global:LASTEXITCODE -ne 0) {
            throw "secret を登録できません: $secretName（gh の終了コード $global:LASTEXITCODE）"
        }

        [System.IO.File]::Move($pendingPath, $CertificatePath, $true)
    }
    catch {
        if ($registrationStarted) {
            # secret が切り替わった可能性があるため、対になる公開証明書を残す。
            throw "$($_.Exception.Message)`n新しい公開証明書を残しました: $pendingPath`n出力先は変えていません。原因を直して -Force を付けて実行し直してください。"
        }
        Remove-Item -LiteralPath $pendingPath -ErrorAction SilentlyContinue
        throw
    }
    finally {
        Remove-CertificateWithKey -Thumbprint $certificate.Thumbprint
    }
}
finally {
    $lock.Dispose()
}

Write-Host "署名の準備が完了しました。"
Write-Host "  件名:     $publisher"
Write-Host "  拇印:     $($certificate.Thumbprint)"
Write-Host "  有効期限: $($certificate.NotAfter.ToString('yyyy-MM-dd'))"
Write-Host "  公開証明書: $CertificatePath"
Write-Host "次の作業: 公開証明書をコミットし、利用する各マシンの管理者 PowerShell で信頼登録してください。"
Write-Host "  Import-Certificate -FilePath <公開証明書> -CertStoreLocation Cert:\LocalMachine\TrustedPeople"
