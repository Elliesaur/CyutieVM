using System.Formats.Asn1;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using AsmResolver.DotNet;
using CyutieVM.CommandLine;
using CyutieVM.Core;

namespace CyutieVM.Commands;

/// <summary>Represents the authority licences are checked against.</summary>
internal sealed class Authority
{
    private readonly X509Certificate2Collection _certificates;
    private readonly byte[] _revocations;

    private Authority(X509Certificate2Collection certificates, byte[] revocations)
    {
        _certificates = certificates;
        _revocations = revocations;
    }

    public static Authority Load(string certificatesPath, string? revocationsPath)
    {
        return Read("the authority", () =>
        {
            var certificates = new X509Certificate2Collection();
            certificates.ImportFromPemFile(certificatesPath);

            return new Authority(certificates, revocationsPath is null ? [] : ReadRevocations(revocationsPath));
        });
    }

    /// <summary>Loads a licence and refuses one that fails the check of this authority.</summary>
    public Licence LoadLicence(string path, string? password)
    {
        var licence = Read("the licence", () => Licence.Load(path, password));
        var refusal = Read("the licence", () => Licence.Refusal(licence.Certificate, _certificates, _revocations));

        return refusal is null ? licence : throw new CommandException($"the licence does not hold: {refusal}");
    }

    /// <summary>Returns <c>null</c> if the artifact has no watermark.</summary>
    public LicenceCheck? Check(ModuleDefinition artifact)
    {
        return Read("the licence", () => Licence.Check(artifact, _certificates, _revocations));
    }

    // Revocation lists are published as PEM or DER and the check reads DER.
    private static byte[] ReadRevocations(string path)
    {
        var bytes = File.ReadAllBytes(path);
        var text = Encoding.ASCII.GetString(bytes);

        return PemEncoding.TryFind(text, out var fields) ? Convert.FromBase64String(text[fields.Base64Data]) : bytes;
    }

    private static T Read<T>(string subject, Func<T> read)
    {
        try
        {
            return read();
        }
        catch (Exception unreadable) when (unreadable is IOException or CryptographicException
                                               or ArgumentException or AsnContentException)
        {
            throw new CommandException($"{subject} cannot be read: {unreadable.Message}");
        }
    }
}
