<#
.SYNOPSIS
  Authenticode-signs files that are not signed yet. Does nothing useful without a certificate: see docs/BUILDING.md, "Signing".
.DESCRIPTION
  Reads SIGNING_CERTIFICATE (base64 of a .pfx) and SIGNING_CERTIFICATE_PASSWORD from the environment, so neither
  appears on a command line, on disk or in a certificate store.
#>
param([Parameter(Mandatory, ValueFromRemainingArguments)][string[]]$Path)
$ErrorActionPreference = 'Stop'
trap { Write-Host "::error title=sign.ps1::$_"; exit 1 }

if (-not $env:SIGNING_CERTIFICATE) { throw 'SIGNING_CERTIFICATE is not set' }
$certificate = [Security.Cryptography.X509Certificates.X509CertificateLoader]::LoadPkcs12(
    [Convert]::FromBase64String($env:SIGNING_CERTIFICATE), $env:SIGNING_CERTIFICATE_PASSWORD)
foreach ($file in Get-Item $Path) {
    if ((Get-AuthenticodeSignature $file).Status -eq 'Valid') { continue }   # keep Microsoft's signatures
    Set-AuthenticodeSignature $file -Certificate $certificate -HashAlgorithm SHA256 -IncludeChain NotRoot -TimestampServer 'http://timestamp.digicert.com' | Out-Null
    $signature = Get-AuthenticodeSignature $file
    if (-not $signature.SignerCertificate -or -not $signature.TimeStamperCertificate) { throw "$($file.Name): $($signature.StatusMessage)" }
    "signed $($file.Name)"
}
