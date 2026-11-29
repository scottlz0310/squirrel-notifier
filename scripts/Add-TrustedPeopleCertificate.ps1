<#
.SYNOPSIS
    公開証明書を LocalMachine\TrustedPeople へ登録する、登録を解除する。

.DESCRIPTION
    署名の検証の間だけ、自己署名の証明書を信頼するために使う。書き込みには管理者権限が要る。
    呼び出し元の試験で差し替えられるように分けている。
#>

# 登録した場合は $true、既に登録されていた場合は $false を返す。呼び出し元は $true の場合だけ解除する。
function Add-TrustedPeopleCertificate {
    param([Parameter(Mandatory)][System.Security.Cryptography.X509Certificates.X509Certificate2]$Certificate)

    $store = [System.Security.Cryptography.X509Certificates.X509Store]::new('TrustedPeople', 'LocalMachine')
    try {
        $store.Open([System.Security.Cryptography.X509Certificates.OpenFlags]::ReadOnly)
        $found = $store.Certificates.Find([System.Security.Cryptography.X509Certificates.X509FindType]::FindByThumbprint, $Certificate.Thumbprint, $false)
        if ($found.Count -gt 0) { return $false }
        $store.Close()
        $store.Open([System.Security.Cryptography.X509Certificates.OpenFlags]::ReadWrite)
        $store.Add($Certificate)
        return $true
    }
    finally {
        $store.Dispose()
    }
}

function Remove-TrustedPeopleCertificate {
    param([Parameter(Mandatory)][System.Security.Cryptography.X509Certificates.X509Certificate2]$Certificate)

    $store = [System.Security.Cryptography.X509Certificates.X509Store]::new('TrustedPeople', 'LocalMachine')
    try {
        $store.Open([System.Security.Cryptography.X509Certificates.OpenFlags]::ReadWrite)
        $store.Remove($Certificate)
    }
    finally {
        $store.Dispose()
    }
}
