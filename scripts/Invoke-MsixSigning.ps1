<#
.SYNOPSIS
    MSIX に署名する。署名の鍵が、コミットされた公開証明書と一致する場合だけ署名する（#569）。

.DESCRIPTION
    鍵と公開証明書が食い違うと、公開証明書を信頼登録したマシンで導入と更新ができなくなる。
    署名する前に、拇印、秘密鍵の有無、件名（マニフェストの Publisher）、有効期間を確認する。
    鍵は署名の間だけ CurrentUser\My に置き、秘密鍵ごと削除する。PFX は PersistKeySet を付けずに
    読み込み、署名の前に失敗した場合も、破棄の時点で鍵のファイルが残らないようにする。
#>
. (Join-Path $PSScriptRoot 'Add-SigningCertificate.ps1')
. (Join-Path $PSScriptRoot 'Remove-CertificateWithKey.ps1')
. (Join-Path $PSScriptRoot 'Assert-MsixSignature.ps1')

function Invoke-MsixSigning {
    param(
        [Parameter(Mandatory)][string]$PackagePath,
        [Parameter(Mandatory)][string]$PfxBase64,
        [Parameter(Mandatory)][string]$CertificatePath,
        [Parameter(Mandatory)][string]$Publisher,
        [Parameter(Mandatory)][string]$SignToolPath,
        [Parameter(Mandatory)][string]$TimestampUrl
    )

    $expected = [System.Security.Cryptography.X509Certificates.X509Certificate2]::new((Resolve-Path -LiteralPath $CertificatePath).ProviderPath)
    $certificate = [System.Security.Cryptography.X509Certificates.X509Certificate2]::new(
        [Convert]::FromBase64String($PfxBase64.Trim()), [string]::Empty,
        [System.Security.Cryptography.X509Certificates.X509KeyStorageFlags]::UserKeySet)
    try {
        if ($certificate.Thumbprint -cne $expected.Thumbprint) {
            throw "署名の鍵がコミットされた公開証明書と一致しません: 鍵=$($certificate.Thumbprint) 公開証明書=$($expected.Thumbprint)"
        }
        if (-not $certificate.HasPrivateKey) {
            throw '署名の鍵に秘密鍵がありません。'
        }
        if ($certificate.Subject -cne $Publisher) {
            throw "署名の証明書の件名がマニフェストの Publisher と一致しません: $($certificate.Subject)"
        }
        $now = Get-Date
        if ($certificate.NotBefore -gt $now -or $certificate.NotAfter -le $now) {
            throw "署名の証明書が有効期間の外です: $($certificate.NotBefore.ToString('yyyy-MM-dd')) - $($certificate.NotAfter.ToString('yyyy-MM-dd'))"
        }

        Add-SigningCertificate -Certificate $certificate
        try {
            $global:LASTEXITCODE = 0
            $output = & $SignToolPath sign /fd SHA256 /sha1 $certificate.Thumbprint /tr $TimestampUrl /td SHA256 $PackagePath 2>&1
            if ($global:LASTEXITCODE -ne 0) {
                throw "MSIX の署名に失敗しました（終了コード $global:LASTEXITCODE）:`n$($output -join "`n")"
            }
        }
        finally {
            Remove-CertificateWithKey -Thumbprint $certificate.Thumbprint
        }
        Assert-MsixSignature -PackagePath $PackagePath -CertificatePath $CertificatePath
    }
    finally {
        $certificate.Dispose()
    }
}
