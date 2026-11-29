<#
.SYNOPSIS
    秘密鍵を持つ証明書を CurrentUser\My に登録する。

.DESCRIPTION
    signtool は拇印で証明書ストアの鍵を使う。呼び出し元の試験で差し替えられるように分けている。
    登録した証明書は、呼び出し元が Remove-CertificateWithKey で削除する。
#>
function Add-SigningCertificate {
    param([Parameter(Mandatory)][System.Security.Cryptography.X509Certificates.X509Certificate2]$Certificate)

    $store = [System.Security.Cryptography.X509Certificates.X509Store]::new('My', 'CurrentUser')
    try {
        $store.Open([System.Security.Cryptography.X509Certificates.OpenFlags]::ReadWrite)
        $store.Add($Certificate)
    }
    finally {
        $store.Dispose()
    }
}
