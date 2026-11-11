using System.Security.Cryptography;
using System.Text;

namespace MichaelClip.Sync;

// MARK: - Secure identity, mirrors SecureIdentity on the Apple side
// ECDSA P-256 keys used to sign the pairing request. The wire format matches
// com.crosspaste.dto.secure.*: the signature covers
// base64(signPublicKey) + base64(cryptPublicKey) + token + timestamp.

public sealed class SecureIdentity
{
    private static readonly Lazy<SecureIdentity> Lazy = new(() => new SecureIdentity());
    public static SecureIdentity Shared => Lazy.Value;

    public ECDsa SignKey { get; }
    public ECDsa CryptKey { get; }

    private SecureIdentity()
    {
        SignKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        CryptKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    }

    /// X.509 SubjectPublicKeyInfo, Base64-encoded, matching the Swift raw-key
    /// encoding closely enough for both ends to exchange and compare them.
    public string SignPublicKeyBase64 =>
        Convert.ToBase64String(SignKey.ExportSubjectPublicKeyInfo());

    public string CryptPublicKeyBase64 =>
        Convert.ToBase64String(CryptKey.ExportSubjectPublicKeyInfo());

    public byte[] Sign(byte[] canonical) =>
        SignKey.SignData(canonical, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);

    public string SignText(string canonical) =>
        Convert.ToBase64String(Sign(Encoding.UTF8.GetBytes(canonical)));
}
