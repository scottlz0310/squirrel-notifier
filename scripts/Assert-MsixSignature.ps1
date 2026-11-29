<#
.SYNOPSIS
    MSIX が、指定の公開証明書の鍵でタイムスタンプ付きの署名をされていることを確認する。

.DESCRIPTION
    署名の証明書は自己署名で、検証するマシンは信頼していない。未信頼の状態（UnknownError）には他の検証の
    失敗も含まれるため、指定の公開証明書を検証の間だけ LocalMachine\TrustedPeople へ登録し、署名の状態が
    Valid の場合だけ受け付ける。署名者の拇印とタイムスタンプの有無も確認する。管理者権限が要る。
#>
. (Join-Path $PSScriptRoot 'Add-TrustedPeopleCertificate.ps1')

function Assert-MsixSignature {
    param(
        [Parameter(Mandatory)][string]$PackagePath,
        [Parameter(Mandatory)][string]$CertificatePath
    )

    $expected = [System.Security.Cryptography.X509Certificates.X509Certificate2]::new((Resolve-Path -LiteralPath $CertificatePath).ProviderPath)
    $added = Add-TrustedPeopleCertificate -Certificate $expected
    try {
        $signature = Get-AuthenticodeSignature -LiteralPath $PackagePath
    }
    finally {
        if ($added) { Remove-TrustedPeopleCertificate -Certificate $expected }
    }
    $status = [string]$signature.Status
    if ($status -cne 'Valid') {
        throw "MSIX の署名が不正です: $status $PackagePath`n$($signature.StatusMessage)"
    }
    if ($null -eq $signature.SignerCertificate -or $signature.SignerCertificate.Thumbprint -cne $expected.Thumbprint) {
        throw "MSIX の署名者が公開証明書と一致しません: $PackagePath"
    }
    if ($null -eq $signature.TimeStamperCertificate) {
        throw "MSIX の署名にタイムスタンプがありません: $PackagePath"
    }
}
