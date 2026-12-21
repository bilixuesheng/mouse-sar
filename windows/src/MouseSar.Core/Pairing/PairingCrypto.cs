using System.Security.Cryptography;
using System.Text;

namespace MouseSar.Core.Pairing;

/// <summary>Certificate fingerprints and 配对证明. Algorithms and test vectors: protocol/pairing-samples.txt.</summary>
public static class PairingCrypto
{
    private static readonly byte[] ProofLabel = "MSAR-PAIR"u8.ToArray();

    /// <summary>SHA-256 of a certificate's DER encoding, as lowercase hex.</summary>
    public static string Fingerprint(ReadOnlySpan<byte> certificateDer) => Convert.ToHexStringLower(SHA256.HashData(certificateDer));

    /// <summary>
    /// HMAC-SHA256 keyed with the pairing secret over "MSAR-PAIR" + the 手机端 and 电脑端 certificate fingerprints.
    /// Binding both fingerprints means a man in the middle (who must present other certificates) cannot reuse it.
    /// </summary>
    public static string Proof(ReadOnlySpan<byte> secret, string clientFingerprint, string serverFingerprint) =>
        Convert.ToHexStringLower(HMACSHA256.HashData(
            secret, [.. ProofLabel, .. Convert.FromHexString(clientFingerprint), .. Convert.FromHexString(serverFingerprint)]));

    public static byte[] PinSecret(string pin) => Encoding.ASCII.GetBytes(pin);

    /// <summary>Compares two hex proofs in constant time; false for anything malformed.</summary>
    public static bool ProofsEqual(string a, string b)
    {
        try { return CryptographicOperations.FixedTimeEquals(Convert.FromHexString(a), Convert.FromHexString(b)); }
        catch (FormatException) { return false; }
    }
}

/// <summary>The content of the 电脑端 pairing QR code (format: protocol/pairing-samples.txt).</summary>
public static class PairingUri
{
    public static string Format(string pcName, IEnumerable<string> hosts, int port, string fingerprint, string token) =>
        $"msar://pair?v=0&n={Uri.EscapeDataString(pcName)}&h={string.Join(',', hosts.Select(Uri.EscapeDataString))}" +
        $"&p={port}&f={fingerprint}&t={token}";
}
