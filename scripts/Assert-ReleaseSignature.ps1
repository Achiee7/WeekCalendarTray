[CmdletBinding()]
param([Parameter(Mandatory)][string[]]$Path)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

foreach ($file in $Path) {
    $signature = Get-AuthenticodeSignature -LiteralPath $file
    if ($signature.Status -ne [System.Management.Automation.SignatureStatus]::Valid -or
        $null -eq $signature.SignerCertificate -or $null -eq $signature.TimeStamperCertificate) {
        throw "Expected a valid, timestamped signature for '$file'. Status $($signature.Status)."
    }
    $key = [System.Security.Cryptography.X509Certificates.RSACertificateExtensions]::GetRSAPublicKey($signature.SignerCertificate)
    if ($null -eq $key) { throw "Expected an RSA signature for '$file'." }
    $key.Dispose()
}
