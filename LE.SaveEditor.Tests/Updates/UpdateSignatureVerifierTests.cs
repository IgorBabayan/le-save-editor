using System.Reflection;
using System.Reflection.Emit;
using System.Security.Cryptography;
using System.Text;

using LE.SaveEditor.Services.Updates;

namespace LE.SaveEditor.Tests.Updates;

public class UpdateSignatureVerifierTests
{
    // Vectors made with openssl exactly as .github/scripts/update_signing.py signs:
    //   printf 'LE Save Editor update' > data.bin
    //   openssl dgst -sha256 -sign <key>.pem -out <key>.sig data.bin
    internal static readonly byte[] SignedData = Encoding.ASCII.GetBytes("LE Save Editor update");

    internal const string EcPublicKeyPem = """
        -----BEGIN PUBLIC KEY-----
        MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAE24m5z+esga+VF6X8pwDdHrkm4thC
        AsN6oOgLpUEaqqwZ6V2i6/EJHEMpAnjQxY/flENoE8oeRyfPTBMJHhovAA==
        -----END PUBLIC KEY-----
        """;

    internal const string EcSignature =
        "MEYCIQD4Rl6jhc0I8cH20M6s/X7YSZUXv4PM8BSbfLiT0+ZW3AIhAPlce5R3aZAJQJ00iGojY1fctfTLJFaHmijsfyvhnptn";

    private const string RsaPublicKeyPem = """
        -----BEGIN PUBLIC KEY-----
        MIIBIjANBgkqhkiG9w0BAQEFAAOCAQ8AMIIBCgKCAQEAj6aXemNwcN8ziYELWC1t
        aBEP+G01BOtWZMkBazyUwS/yYNJRXS6UqdQb6txtMfZ8/siKCXl4wtrA0odX9enR
        a8olaGUEaucyDgfmZS9UZ6Hm8EP4QKebUnlkJdEHXR6Ny2LaKmTNgHyFh2S4iqZR
        oK+TjXVtfiH+ItTpuR4gv2XeAqHyJRcnPh8IxJVcU0bg5AHtjR3kWvb1jqQjCdtS
        haOItUeOuA+y+M0StNdB6V2O/QhA3zOjfG5hXaa7uKZEd7ArfW98iU6DLnnvwMVO
        Yhc67ru27oZ0ywT+xp7Ve45x6MTMEJILMtRSFxYvQ25VPTcaXS6uvw6c70YNgxc/
        twIDAQAB
        -----END PUBLIC KEY-----
        """;

    private const string RsaPkcs1PublicKeyPem = """
        -----BEGIN RSA PUBLIC KEY-----
        MIIBCgKCAQEAj6aXemNwcN8ziYELWC1taBEP+G01BOtWZMkBazyUwS/yYNJRXS6U
        qdQb6txtMfZ8/siKCXl4wtrA0odX9enRa8olaGUEaucyDgfmZS9UZ6Hm8EP4QKeb
        UnlkJdEHXR6Ny2LaKmTNgHyFh2S4iqZRoK+TjXVtfiH+ItTpuR4gv2XeAqHyJRcn
        Ph8IxJVcU0bg5AHtjR3kWvb1jqQjCdtShaOItUeOuA+y+M0StNdB6V2O/QhA3zOj
        fG5hXaa7uKZEd7ArfW98iU6DLnnvwMVOYhc67ru27oZ0ywT+xp7Ve45x6MTMEJIL
        MtRSFxYvQ25VPTcaXS6uvw6c70YNgxc/twIDAQAB
        -----END RSA PUBLIC KEY-----
        """;

    private const string RsaSignature =
        "Zb7JIUeyqEaKLn7e/J/BVBg/BrYWgKNnqJdKaHm9lWEPUqzgtSvgsGaTPHOq3rnVGuhQ1eD2to0xTxh8KVmVyjkmeHaDqV/Syg+Y4ObtWKkq3HD1" +
        "gKBsOAOppEOa3LZcON/Dcei4eSt9RNgc7VzSSrg0lUHvkpmd1LS4ZOqF4Sri7KUHtplUvOD9q4/NOHZmeHcpL4M9yJ5ej5rV2/dJhmaG1iE/cbexVF3+" +
        "Z86UQtp2s1D8U5iiuphzchWJohHHDNcaH+sRph74hCHtLABBGOszglg81cCnzhQAA22/9CwpAXGCRFf63aQ7mcIsKaWwL8n4xFISU6Y53Et1d1a7rg==";

    [Theory]
    [InlineData(EcPublicKeyPem, EcSignature, "ECDSA")]
    [InlineData(RsaPublicKeyPem, RsaSignature, "RSA")]
    [InlineData(RsaPkcs1PublicKeyPem, RsaSignature, "RSA")]
    public void VerifyData_accepts_openssl_signatures(string publicKey, string signature, string algorithm)
    {
        using var verifier = UpdateSignatureVerifier.Create(publicKey);

        Assert.Equal(algorithm, verifier.Algorithm);
        Assert.True(verifier.VerifyData(SignedData, Convert.FromBase64String(signature)));
    }

    [Theory]
    [InlineData(EcPublicKeyPem, EcSignature)]
    [InlineData(RsaPublicKeyPem, RsaSignature)]
    public void VerifySha256_accepts_the_digest_of_the_signed_data(string publicKey, string signature)
    {
        using var verifier = UpdateSignatureVerifier.Create(publicKey);

        Assert.True(verifier.VerifySha256(SHA256.HashData(SignedData), Convert.FromBase64String(signature)));
    }

    [Theory]
    [InlineData(EcPublicKeyPem, EcSignature)]
    [InlineData(RsaPublicKeyPem, RsaSignature)]
    public void VerifyData_rejects_changed_data(string publicKey, string signature)
    {
        using var verifier = UpdateSignatureVerifier.Create(publicKey);
        var changed = SignedData.ToArray();
        changed[0] ^= 1;

        Assert.False(verifier.VerifyData(changed, Convert.FromBase64String(signature)));
    }

    [Theory]
    [InlineData(EcPublicKeyPem, EcSignature)]
    [InlineData(RsaPublicKeyPem, RsaSignature)]
    public void VerifyData_rejects_changed_signature(string publicKey, string signature)
    {
        using var verifier = UpdateSignatureVerifier.Create(publicKey);
        var changed = Convert.FromBase64String(signature);
        changed[^1] ^= 1;

        Assert.False(verifier.VerifyData(SignedData, changed));
    }

    [Fact]
    public void VerifyData_rejects_a_signature_of_another_key()
    {
        using var verifier = UpdateSignatureVerifier.Create(EcPublicKeyPem);
        using var other = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var signature = other.SignData(SignedData, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);

        Assert.False(verifier.VerifyData(SignedData, signature));
    }

    [Fact]
    public void VerifyData_rejects_a_signature_made_for_the_other_algorithm()
    {
        using var verifier = UpdateSignatureVerifier.Create(EcPublicKeyPem);

        Assert.False(verifier.VerifyData(SignedData, Convert.FromBase64String(RsaSignature)));
    }

    [Theory]
    [InlineData(EcPublicKeyPem)]
    [InlineData(RsaPublicKeyPem)]
    public void VerifySha256_rejects_malformed_input(string publicKey)
    {
        using var verifier = UpdateSignatureVerifier.Create(publicKey);
        var hash = SHA256.HashData(SignedData);

        Assert.False(verifier.VerifySha256(hash, []));
        Assert.False(verifier.VerifySha256(hash, [1, 2, 3]));
        Assert.False(verifier.VerifySha256(hash, new byte[UpdateSignatureVerifier.MaxSignatureLength + 1]));
        Assert.False(verifier.VerifySha256(hash.AsSpan(1), Convert.FromBase64String(EcSignature)));
    }

    [Fact]
    public void VerifyData_accepts_ieee_p1363_ecdsa_signatures()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP384);
        using var verifier = UpdateSignatureVerifier.Create(key.ExportSubjectPublicKeyInfoPem());
        var signature = key.SignData(SignedData, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);

        Assert.True(verifier.VerifyData(SignedData, signature));
    }

    [Fact]
    public void Create_accepts_base64_der_as_built_into_release_builds()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var verifier = UpdateSignatureVerifier.Create(Convert.ToBase64String(key.ExportSubjectPublicKeyInfo()));
        var signature = key.SignData(SignedData, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);

        Assert.True(verifier.VerifyData(SignedData, signature));
    }

    [Fact]
    public void Create_accepts_pem_with_literal_line_breaks()
    {
        var oneLine = EcPublicKeyPem.ReplaceLineEndings("\\n");

        using var verifier = UpdateSignatureVerifier.Create(oneLine);

        Assert.True(verifier.VerifyData(SignedData, Convert.FromBase64String(EcSignature)));
    }

    [Theory]
    [InlineData("not a key")]
    [InlineData("AAAA")]
    [InlineData("-----BEGIN PUBLIC KEY-----\nAAAA\n-----END PUBLIC KEY-----")]
    [InlineData("-----BEGIN PUBLIC KEY-----\nbroken")]
    public void Create_rejects_invalid_keys(string publicKey)
    {
        Assert.Throws<FormatException>(() => UpdateSignatureVerifier.Create(publicKey));
        Assert.False(UpdateSignatureVerifier.TryCreate(publicKey, out var verifier));
        Assert.Null(verifier);
    }

    [Fact]
    public void Create_rejects_private_keys()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);

        Assert.Throws<FormatException>(() => UpdateSignatureVerifier.Create(key.ExportPkcs8PrivateKeyPem()));
    }

    [Fact]
    public void Create_rejects_short_rsa_keys()
    {
        using var key = RSA.Create(1024);

        Assert.Throws<FormatException>(() => UpdateSignatureVerifier.Create(key.ExportSubjectPublicKeyInfoPem()));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void TryCreate_returns_false_without_a_key(string? publicKey)
    {
        Assert.False(UpdateSignatureVerifier.TryCreate(publicKey, out var verifier));
        Assert.Null(verifier);
    }

    [Fact]
    public void TryCreate_returns_a_verifier_for_a_valid_key()
    {
        Assert.True(UpdateSignatureVerifier.TryCreate(EcPublicKeyPem, out var verifier));

        using (verifier)
            Assert.True(verifier!.VerifyData(SignedData, Convert.FromBase64String(EcSignature)));
    }

    [Fact]
    public void GetEmbeddedPublicKey_reads_the_assembly_metadata()
    {
        var assembly = CreateAssembly(
            new AssemblyMetadataAttributeData("Other", "x"),
            new AssemblyMetadataAttributeData(UpdateSignatureVerifier.MetadataKey, "KEY"));

        Assert.Equal("KEY", UpdateSignatureVerifier.GetEmbeddedPublicKey(assembly));
    }

    [Fact]
    public void GetEmbeddedPublicKey_returns_null_without_metadata()
    {
        var assembly = CreateAssembly(new AssemblyMetadataAttributeData(UpdateSignatureVerifier.MetadataKey, ""));

        Assert.Null(UpdateSignatureVerifier.GetEmbeddedPublicKey(assembly));
        Assert.Null(UpdateSignatureVerifier.GetEmbeddedPublicKey(typeof(UpdateSignatureVerifierTests).Assembly));
    }

    private readonly record struct AssemblyMetadataAttributeData(string Key, string Value);

    private static Assembly CreateAssembly(params AssemblyMetadataAttributeData[] metadata)
    {
        var constructor = typeof(AssemblyMetadataAttribute).GetConstructor([typeof(string), typeof(string)])!;
        return AssemblyBuilder.DefineDynamicAssembly(
            new AssemblyName($"UpdateKeyTest{Guid.NewGuid():N}"),
            AssemblyBuilderAccess.Run,
            metadata.Select(m => new CustomAttributeBuilder(constructor, [m.Key, m.Value])));
    }
}
