using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace MouseSar.Core.Net;

/// <summary>
/// The 电脑端's long-lived TLS identity: a self-signed ECDSA P-256 certificate. 手机端 remember its fingerprint
/// when they pair, so it must survive restarts and updates.
/// </summary>
public static class PcIdentity
{
    public static X509Certificate2 LoadOrCreate(string path)
    {
        if (File.Exists(path))
        {
            try { return X509CertificateLoader.LoadPkcs12FromFile(path, null, X509KeyStorageFlags.UserKeySet); }
            catch (CryptographicException) { /* broken file: make a new identity; 手机端 will have to pair again */ }
        }
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=Mouse SAR", key, HashAlgorithmName.SHA256);
        using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(30));
        var pfx = certificate.Export(X509ContentType.Pkcs12);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, pfx);
        // Re-import from PKCS#12 so SChannel can use the private key for the server handshake.
        return X509CertificateLoader.LoadPkcs12(pfx, null, X509KeyStorageFlags.UserKeySet);
    }
}
