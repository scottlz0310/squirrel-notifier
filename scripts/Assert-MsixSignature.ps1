<#
.SYNOPSIS
    MSIX が、指定の公開証明書の鍵でタイムスタンプ付きの署名をされていることを確認する。

.DESCRIPTION
    検証するマシンは証明書を信頼していないため、署名の状態が Valid であることは求めない。
    内容の改変（HashMismatch）と未署名は拒否し、署名者の拇印とタイムスタンプの有無を見る。
#>
function Assert-MsixSignature {
    param(
        [Parameter(Mandatory)][string]$PackagePath,
        [Parameter(Mandatory)][string]$CertificatePath
    )

    $expected = [System.Security.Cryptography.X509Certificates.X509Certificate2]::new((Resolve-Path -LiteralPath $CertificatePath).ProviderPath)
    $signature = Get-AuthenticodeSignature -LiteralPath $PackagePath
    $status = [string]$signature.Status
    if ($status -notin @('Valid', 'UnknownError', 'NotTrusted')) {
        throw "MSIX の署名が不正です: $status $PackagePath"
    }
    if ($null -eq $signature.SignerCertificate -or $signature.SignerCertificate.Thumbprint -cne $expected.Thumbprint) {
        throw "MSIX の署名者が公開証明書と一致しません: $PackagePath"
    }
    if ($null -eq $signature.TimeStamperCertificate) {
        throw "MSIX の署名にタイムスタンプがありません: $PackagePath"
    }
}
