<#
.SYNOPSIS
    MSIX の署名のテストで使う、使い捨ての証明書と署名の結果。
#>

# 試験の中だけで使う自己署名証明書を作る。Windows 以外でも動くように .NET で作る。
function New-TestSigningCertificate {
    param(
        [Parameter(Mandatory)][string]$CertificatePath,
        [string]$Subject = 'CN=scottlz0310',
        [int]$NotBeforeDays = -1,
        [int]$NotAfterDays = 30
    )

    $rsa = [System.Security.Cryptography.RSA]::Create(2048)
    try {
        $request = [System.Security.Cryptography.X509Certificates.CertificateRequest]::new(
            $Subject, $rsa, [System.Security.Cryptography.HashAlgorithmName]::SHA256,
            [System.Security.Cryptography.RSASignaturePadding]::Pkcs1)
        $certificate = $request.CreateSelfSigned(
            [DateTimeOffset]::UtcNow.AddDays($NotBeforeDays), [DateTimeOffset]::UtcNow.AddDays($NotAfterDays))
        try {
            New-Item -ItemType Directory -Path (Split-Path -Parent $CertificatePath) -Force | Out-Null
            [System.IO.File]::WriteAllBytes($CertificatePath, $certificate.Export([System.Security.Cryptography.X509Certificates.X509ContentType]::Cert))
            return [pscustomobject]@{
                Thumbprint = $certificate.Thumbprint
                PfxBase64  = [Convert]::ToBase64String($certificate.Export([System.Security.Cryptography.X509Certificates.X509ContentType]::Pfx))
                PublicOnlyBase64 = [Convert]::ToBase64String($certificate.Export([System.Security.Cryptography.X509Certificates.X509ContentType]::Cert))
            }
        }
        finally { $certificate.Dispose() }
    }
    finally { $rsa.Dispose() }
}

function New-TestSignature([string]$Thumbprint, [string]$Status = 'Valid', [bool]$Timestamped = $true) {
    return [pscustomobject]@{
        Status                 = $Status
        StatusMessage          = "$Status message"
        SignerCertificate      = if ($Thumbprint) { [pscustomobject]@{ Thumbprint = $Thumbprint } } else { $null }
        TimeStamperCertificate = if ($Timestamped) { [pscustomobject]@{ Subject = 'timestamp' } } else { $null }
    }
}
