using System.Numerics;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using AsmResolver.DotNet;
using CyutieVM.Core.Compile;
using CyutieVM.Core.Crypto.Licences;

namespace CyutieVM.Core;

/// <summary>Represents a licence: a certificate an authority issued for the licensee's own key.</summary>
public sealed class Licence
{
    private readonly ECDsa _key;

    private Licence(X509Certificate2 certificate, ECDsa key)
    {
        Certificate = certificate;
        _key = key;
    }

    /// <summary>Gets the certificate the authority issued.</summary>
    public X509Certificate2 Certificate { get; }

    /// <summary>Gets the licensee's identifier. It is the common name the certificate was issued to.</summary>
    public ReadOnlyMemory<byte> LicenseeId => Encoding.UTF8.GetBytes(Certificate.GetNameInfo(X509NameType.SimpleName, false));

    /// <summary>Loads a licence and the licensee's key from a PKCS #12 file.</summary>
    /// <param name="path">The file the authority issued.</param>
    /// <param name="password">The password the file is encrypted with.</param>
    /// <returns>The licence.</returns>
    /// <exception cref="ArgumentException">Occurs when the file holds no ECDSA private key.</exception>
    public static Licence Load(string path, string? password)
    {
        if (path is null) throw new ArgumentNullException(nameof(path));

        var certificate = X509CertificateLoader.LoadPkcs12FromFile(path, password, X509KeyStorageFlags.EphemeralKeySet);

        return new Licence(certificate, certificate.GetECDsaPrivateKey()
                                        ?? throw new ArgumentException("The licence holds no ECDSA private key.", nameof(path)));
    }

    /// <summary>Signs a build's mark with the licensee's key.</summary>
    /// <param name="mark">The mark the build is issued under.</param>
    /// <returns>The signature an artifact publishes beside the mark.</returns>
    public byte[] Sign(Mark mark)
    {
        if (mark is null) throw new ArgumentNullException(nameof(mark));

        return _key.SignData(mark.ToSalt(), HashAlgorithmName.SHA256);
    }

    /// <summary>Reads which licence built an artifact and whether the authority stands behind it.</summary>
    /// <param name="artifact">The protected module.</param>
    /// <param name="authority">The authority's root certificate and the issuing certificates under it.</param>
    /// <param name="revocations">The issuing certificate's revocation list. Empty when none is checked.</param>
    /// <returns>The licence check. It is <c>null</c> when the module publishes no watermark.</returns>
    public static LicenceCheck? Check(
        ModuleDefinition artifact, X509Certificate2Collection authority, ReadOnlySpan<byte> revocations)
    {
        if (artifact is null) throw new ArgumentNullException(nameof(artifact));
        if (authority is null) throw new ArgumentNullException(nameof(authority));

        if (Watermark.Read(artifact) is not var (mark, signature, certificate)) return null;

        var licensee = Encoding.UTF8.GetString(mark.LicenseeId.Span);
        if (signature is null || certificate is null)
            return new LicenceCheck(licensee, null, "The artifact was built under no licence.");

        using var licence = X509CertificateLoader.LoadCertificate(certificate);
        if (licence.GetECDsaPublicKey() is not { } key || !key.VerifyData(mark.ToSalt(), signature, HashAlgorithmName.SHA256))
            return new LicenceCheck(licensee, licence.SerialNumber, "The signature over the mark is not the licence's.");

        if (licence.GetNameInfo(X509NameType.SimpleName, false) != licensee)
            return new LicenceCheck(licensee, licence.SerialNumber, "The mark names a licensee the licence was not issued to.");

        return new LicenceCheck(licensee, licence.SerialNumber, Refusal(licence, authority, revocations));
    }

    /// <summary>Returns the reason the authority does not stand behind a licence certificate.</summary>
    /// <param name="licence">The licence's certificate.</param>
    /// <param name="authority">The authority's root certificate and the issuing certificates under it.</param>
    /// <param name="revocations">The issuing certificate's revocation list. Empty when none is checked.</param>
    /// <returns>The reason. It is <c>null</c> when the authority accepts the licence.</returns>
    public static string? Refusal(X509Certificate2 licence, X509Certificate2Collection authority, ReadOnlySpan<byte> revocations)
    {
        if (licence is null) throw new ArgumentNullException(nameof(licence));
        if (authority is null) throw new ArgumentNullException(nameof(authority));

        using var chain = new X509Chain();
        chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
        chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
        foreach (var certificate in authority)
            (certificate.SubjectName.RawData.AsSpan().SequenceEqual(certificate.IssuerName.RawData)
                ? chain.ChainPolicy.CustomTrustStore
                : chain.ChainPolicy.ExtraStore).Add(certificate);

        if (!chain.Build(licence))
            return string.Join(" ", chain.ChainStatus.Select(status => status.StatusInformation.Trim()));

        if (revocations.IsEmpty) return null;

        var serial = new BigInteger(licence.SerialNumberBytes.Span, isUnsigned: false, isBigEndian: true);

        return RevocationList.Revokes(revocations, chain.ChainElements[1].Certificate, serial)
            ? $"The licence {licence.SerialNumber} is revoked."
            : null;
    }
}
