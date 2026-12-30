using System.Formats.Asn1;
using System.Numerics;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace CyutieVM.Core.Crypto.Licences;

internal static class RevocationList
{
    private static readonly Dictionary<string, HashAlgorithmName> HashByOid = new(StringComparer.Ordinal)
    {
        ["1.2.840.10045.4.3.2"] = HashAlgorithmName.SHA256,
        ["1.2.840.10045.4.3.3"] = HashAlgorithmName.SHA384,
        ["1.2.840.10045.4.3.4"] = HashAlgorithmName.SHA512
    };

    /// <summary>Determines whether a revocation list contains a serial.</summary>
    /// <exception cref="CryptographicException">Occurs when the issuer did not sign the list.</exception>
    public static bool Revokes(ReadOnlySpan<byte> list, X509Certificate2 issuer, BigInteger serial)
    {
        var outer = new AsnReader(list.ToArray(), AsnEncodingRules.DER).ReadSequence();
        var signedPart = outer.PeekEncodedValue();
        var body = outer.ReadSequence();
        var algorithm = outer.ReadSequence().ReadObjectIdentifier();
        var signature = outer.ReadBitString(out _);

        if (!HashByOid.TryGetValue(algorithm, out var hash) || issuer.GetECDsaPublicKey() is not { } key
            || !key.VerifyData(signedPart.Span, signature, hash, DSASignatureFormat.Rfc3279DerSequence))
            throw new CryptographicException("The revocation list is not one the issuing certificate signed.");

        // The version, the signature algorithm, the issuer and the two update times come before the entries.
        if (body.PeekTag().HasSameClassAndValue(Asn1Tag.Integer)) body.ReadInteger();
        body.ReadSequence();
        body.ReadSequence();
        body.ReadEncodedValue();
        if (body.HasData && IsTime(body.PeekTag())) body.ReadEncodedValue();
        if (!body.HasData || !body.PeekTag().HasSameClassAndValue(Asn1Tag.Sequence)) return false;

        var entries = body.ReadSequence();
        while (entries.HasData)
            if (entries.ReadSequence().ReadInteger() == serial)
                return true;

        return false;
    }

    private static bool IsTime(Asn1Tag tag)
    {
        return tag.HasSameClassAndValue(Asn1Tag.UtcTime) || tag.HasSameClassAndValue(Asn1Tag.GeneralizedTime);
    }
}
