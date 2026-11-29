<#
.SYNOPSIS
    CurrentUser\My の証明書を、秘密鍵ごと削除する。

.DESCRIPTION
    証明書プロバイダーの -DeleteKey は Windows だけにあるため、呼び出し元の試験で
    差し替えられるように分けている。
#>
function Remove-CertificateWithKey {
    param([Parameter(Mandatory)][string]$Thumbprint)

    Remove-Item -LiteralPath "Cert:\CurrentUser\My\$Thumbprint" -DeleteKey
}
