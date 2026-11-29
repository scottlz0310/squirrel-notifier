<#
.SYNOPSIS
    MSIX の署名に使う自己署名証明書を作り、秘密鍵を GitHub の Environment の secret に登録します（#569）。

.DESCRIPTION
    公開の workflow が MSIX に署名するための準備です。署名鍵を管理する人が、手元の Windows で実行します。
    管理者権限は要りません。

    1. 指定したブランチからだけ使える GitHub の Environment を用意します。
    2. 件名がマニフェストの Publisher と一致する、コード署名用の証明書（CA ではない）を作ります。
    3. 秘密鍵は、乱数のパスワードで保護した PFX にして gh の標準入力から secret に登録します。
       ファイルには書き出さず、画面にも表示しません。
    4. 公開証明書（.cer）をリポジトリに書き出します。コミットして、利用する各マシンで信頼登録します。
    5. このマシンの証明書ストアから、作った証明書を秘密鍵ごと削除します。

    登録する secret は MSIX_SIGNING_PFX（Base64）と MSIX_SIGNING_PASSWORD です。
    利用する側は、読み取った値の前後の空白と改行を取り除いてください。

.PARAMETER Repository
    secret を登録するリポジトリ（owner/repo）。省略すると、現在のディレクトリのリポジトリです。

.PARAMETER Environment
    secret を置く GitHub の Environment。

.PARAMETER Branch
    Environment を使えるブランチ。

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
#Requires -Version 7.0
[CmdletBinding()]
param(
    [string]$Repository,
    [string]$Environment = 'msix-signing',
    [string]$Branch = 'main',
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

$secretNames = @('MSIX_SIGNING_PFX', 'MSIX_SIGNING_PASSWORD')

function Invoke-Gh([string[]]$Arguments, [string]$Failure) {
    $global:LASTEXITCODE = 0
    $output = gh @Arguments
    if ($global:LASTEXITCODE -ne 0) { throw "$Failure（gh の終了コード $global:LASTEXITCODE）" }
    return $output
}

if ((Test-Path -LiteralPath $CertificatePath) -and -not $Force) {
    throw "公開証明書が既にあります: $CertificatePath（置き換える場合は -Force）"
}

[xml]$manifest = Get-Content -LiteralPath (Join-Path $msixRoot 'AppxManifest.xml') -Raw -Encoding utf8
$publisher = $manifest.Package.Identity.Publisher

if (-not $Repository) {
    $Repository = Invoke-Gh @('repo', 'view', '--json', 'nameWithOwner', '--jq', '.nameWithOwner') 'リポジトリを特定できません'
}

# secret を置く前に、指定したブランチからしか使えないことを確かめる。
$environments = @(Invoke-Gh @('api', "repos/$Repository/environments", '--jq', '.environments[].name') 'Environment の一覧を取得できません')
$policyEndpoint = "repos/$Repository/environments/$Environment/deployment-branch-policies"
if ($Environment -cnotin $environments) {
    Invoke-Gh @('api', '--method', 'PUT', "repos/$Repository/environments/$Environment",
        '-F', 'deployment_branch_policy[protected_branches]=false',
        '-F', 'deployment_branch_policy[custom_branch_policies]=true') "Environment を作成できません: $Environment" | Out-Null
}
else {
    $custom = Invoke-Gh @('api', "repos/$Repository/environments/$Environment", '--jq', '.deployment_branch_policy.custom_branch_policies') "Environment を取得できません: $Environment"
    if ("$custom" -ne 'true') {
        throw "Environment '$Environment' がブランチを限定していません。設定を直すか、削除してから実行してください。"
    }
}
$branches = @(Invoke-Gh @('api', $policyEndpoint, '--jq', '.branch_policies[].name') 'ブランチの制限を取得できません')
$others = @($branches | Where-Object { $_ -cne $Branch })
if ($others.Count -ne 0) {
    throw "Environment '$Environment' は '$Branch' 以外からも使えます: $($others -join ', ')"
}
if ($Branch -cnotin $branches) {
    Invoke-Gh @('api', '--method', 'POST', $policyEndpoint, '-f', "name=$Branch", '-f', 'type=branch') "ブランチの制限を追加できません: $Branch" | Out-Null
}

$existing = @(Invoke-Gh @('secret', 'list', '--env', $Environment, '--repo', $Repository, '--json', 'name', '--jq', '.[].name') 'secret の一覧を取得できません')
if (-not $Force -and @($secretNames | Where-Object { $_ -cin $existing }).Count -ne 0) {
    throw "署名の secret が既に登録されています（置き換える場合は -Force）"
}

$certificate = New-SelfSignedCertificate -Type Custom -Subject $publisher -FriendlyName 'Squirrel Notifier MSIX 署名' `
    -KeyUsage DigitalSignature -KeyAlgorithm RSA -KeyLength 3072 -HashAlgorithm SHA256 `
    -NotAfter (Get-Date).AddYears($ValidYears) -CertStoreLocation 'Cert:\CurrentUser\My' -KeyExportPolicy Exportable `
    -TextExtension @('2.5.29.37={text}1.3.6.1.5.5.7.3.3', '2.5.29.19={text}')
try {
    $random = [byte[]]::new(32)
    [System.Security.Cryptography.RandomNumberGenerator]::Fill($random)
    $password = [Convert]::ToBase64String($random)
    $pfx = [Convert]::ToBase64String($certificate.Export([System.Security.Cryptography.X509Certificates.X509ContentType]::Pfx, $password))

    # 値は引数に置かず標準入力で渡す（プロセスの一覧やログに残さない）。
    foreach ($secret in @(@{ Name = $secretNames[0]; Value = $pfx }, @{ Name = $secretNames[1]; Value = $password })) {
        $global:LASTEXITCODE = 0
        $secret.Value | gh secret set $secret.Name --env $Environment --repo $Repository
        if ($global:LASTEXITCODE -ne 0) {
            throw "secret を登録できません: $($secret.Name)（-Force を付けて実行し直してください）"
        }
    }

    New-Item -ItemType Directory -Path (Split-Path -Parent $CertificatePath) -Force | Out-Null
    Export-Certificate -Cert $certificate -FilePath $CertificatePath -Force | Out-Null
}
finally {
    Remove-CertificateWithKey -Thumbprint $certificate.Thumbprint
}

Write-Host "署名の準備が完了しました。"
Write-Host "  件名:     $publisher"
Write-Host "  拇印:     $($certificate.Thumbprint)"
Write-Host "  有効期限: $($certificate.NotAfter.ToString('yyyy-MM-dd'))"
Write-Host "  公開証明書: $CertificatePath"
Write-Host "次の作業: 公開証明書をコミットし、利用する各マシンの管理者 PowerShell で信頼登録してください。"
Write-Host "  Import-Certificate -FilePath <公開証明書> -CertStoreLocation Cert:\LocalMachine\TrustedPeople"
