using System.Reflection;
using System.Security.Cryptography;

namespace LE.SaveEditor.Services.Updates;

/// <summary>
/// Checks the signatures that <c>.github/scripts/update_signing.py</c> writes next to every release package
/// (<c>&lt;package&gt;.sig</c>: <c>openssl dgst -sha256 -sign</c> over the package, made with the
/// <c>UPDATE_SIGNING_KEY</c> secret).
/// </summary>
/// <remarks>
/// The public key (<c>UPDATE_PUBLIC_KEY</c> secret) is built into release builds as assembly metadata
/// (<c>-p:UpdatePublicKey=&lt;base64 DER&gt;</c>, see LE.SaveEditor.csproj). Supported keys: RSA (2048 bits or more,
/// PKCS#1 v1.5 signatures) and ECDSA on P-256, P-384 or P-521 (DER signatures as openssl writes them, or IEEE P1363).
/// The verifier works on the SHA-256 of the package, so the download is hashed once for both checks.
/// </remarks>
public sealed class UpdateSignatureVerifier : IDisposable
{
    /// <summary>Key of the <see cref="AssemblyMetadataAttribute"/> holding the public key.</summary>
    public const string MetadataKey = "UpdatePublicKey";

    /// <summary>Extension of the signature asset published next to each package.</summary>
    public const string SignatureExtension = ".sig";

    /// <summary>Upper bound for a signature file (an RSA-16384 signature is 2 KB); larger files are rejected.</summary>
    public const int MaxSignatureLength = 16 * 1024;

    private const int MinRsaKeySize = 2048;

    private readonly RSA? _rsa;
    private readonly ECDsa? _ecdsa;
    private readonly int _p1363SignatureLength;

    private UpdateSignatureVerifier(RSA rsa) => _rsa = rsa;

    private UpdateSignatureVerifier(ECDsa ecdsa)
    {
        _ecdsa = ecdsa;
        _p1363SignatureLength = ecdsa.GetMaxSignatureSize(DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
    }

    /// <summary>"RSA" or "ECDSA".</summary>
    public string Algorithm => _rsa is not null ? "RSA" : "ECDSA";

    /// <summary>Returns the public key built into <paramref name="assembly"/>, or <c>null</c> if it has none.</summary>
    public static string? GetEmbeddedPublicKey(Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);

        foreach (var attribute in assembly.GetCustomAttributes<AssemblyMetadataAttribute>())
        {
            if (attribute.Key == MetadataKey && !string.IsNullOrWhiteSpace(attribute.Value))
                return attribute.Value;
        }

        return null;
    }

    /// <summary>
    /// Creates a verifier for a public key given as PEM (<c>PUBLIC KEY</c> or <c>RSA PUBLIC KEY</c>) or as base64 of the
    /// DER SubjectPublicKeyInfo.
    /// </summary>
    /// <exception cref="FormatException">The text is not a supported RSA or ECDSA public key.</exception>
    public static UpdateSignatureVerifier Create(string publicKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(publicKey);

        // Secrets pasted on one line sometimes keep their line breaks as literal "\n".
        var text = publicKey.Replace("\\n", "\n", StringComparison.Ordinal).Trim();
        var isRsaPublicKey = false;
        byte[] der;

        try
        {
            if (text.Contains("-----BEGIN", StringComparison.Ordinal))
            {
                var fields = PemEncoding.Find(text);
                var label = text[fields.Label];
                isRsaPublicKey = label == "RSA PUBLIC KEY";
                if (!isRsaPublicKey && label != "PUBLIC KEY")
                    throw new FormatException($"Expected a PUBLIC KEY, found {label}.");

                der = Convert.FromBase64String(text[fields.Base64Data]);
            }
            else
            {
                der = Convert.FromBase64String(text);
            }
        }
        catch (ArgumentException ex)
        {
            throw new FormatException("The update public key is not valid PEM.", ex);
        }

        return isRsaPublicKey ? CreateRsa(der, pkcs1: true) : CreateFromSubjectPublicKeyInfo(der);
    }

    /// <summary>Like <see cref="Create"/>, but returns <c>false</c> instead of throwing.</summary>
    public static bool TryCreate(string? publicKey, out UpdateSignatureVerifier? verifier)
    {
        verifier = null;
        if (string.IsNullOrWhiteSpace(publicKey))
            return false;

        try
        {
            verifier = Create(publicKey);
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    /// <summary>Checks <paramref name="signature"/> against the SHA-256 digest of the signed file.</summary>
    /// <returns><c>true</c> only for a valid signature; malformed input gives <c>false</c>.</returns>
    public bool VerifySha256(ReadOnlySpan<byte> sha256, ReadOnlySpan<byte> signature)
    {
        if (sha256.Length != SHA256.HashSizeInBytes || signature.IsEmpty || signature.Length > MaxSignatureLength)
            return false;

        try
        {
            if (_rsa is not null)
                return _rsa.VerifyHash(sha256, signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);

            return _ecdsa!.VerifyHash(sha256, signature, DSASignatureFormat.Rfc3279DerSequence)
                   || (signature.Length == _p1363SignatureLength
                       && _ecdsa.VerifyHash(sha256, signature, DSASignatureFormat.IeeeP1363FixedFieldConcatenation));
        }
        catch (CryptographicException)
        {
            return false;
        }
    }

    /// <summary>Checks <paramref name="signature"/> against <paramref name="data"/>.</summary>
    public bool VerifyData(ReadOnlySpan<byte> data, ReadOnlySpan<byte> signature)
    {
        Span<byte> hash = stackalloc byte[SHA256.HashSizeInBytes];
        SHA256.HashData(data, hash);
        return VerifySha256(hash, signature);
    }

    public void Dispose()
    {
        _rsa?.Dispose();
        _ecdsa?.Dispose();
    }

    private static UpdateSignatureVerifier CreateFromSubjectPublicKeyInfo(byte[] der)
    {
        // ECDSA first: the recommended key type, and ImportSubjectPublicKeyInfo rejects RSA keys right at the OID.
        var ecdsa = ECDsa.Create();
        try
        {
            ecdsa.ImportSubjectPublicKeyInfo(der, out var read);
            if (read != der.Length)
                throw new FormatException("The update public key has trailing data.");

            return new UpdateSignatureVerifier(ecdsa);
        }
        catch (CryptographicException)
        {
            ecdsa.Dispose();
        }
        catch
        {
            ecdsa.Dispose();
            throw;
        }

        return CreateRsa(der, pkcs1: false);
    }

    private static UpdateSignatureVerifier CreateRsa(byte[] der, bool pkcs1)
    {
        var rsa = RSA.Create();
        try
        {
            int read;
            if (pkcs1)
                rsa.ImportRSAPublicKey(der, out read);
            else
                rsa.ImportSubjectPublicKeyInfo(der, out read);

            if (read != der.Length)
                throw new FormatException("The update public key has trailing data.");
            if (rsa.KeySize < MinRsaKeySize)
                throw new FormatException($"The RSA update key has {rsa.KeySize} bits; at least {MinRsaKeySize} are required.");

            return new UpdateSignatureVerifier(rsa);
        }
        catch (CryptographicException ex)
        {
            rsa.Dispose();
            throw new FormatException("The update public key is not a supported RSA or ECDSA key.", ex);
        }
        catch
        {
            rsa.Dispose();
            throw;
        }
    }
}
