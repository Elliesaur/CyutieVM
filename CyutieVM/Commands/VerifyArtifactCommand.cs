using CyutieVM.CommandLine;

namespace CyutieVM.Commands;

/// <summary>Checks the licence a protected assembly was built under.</summary>
internal static class VerifyArtifactCommand
{
    private const int NotLicensed = 2;

    public static int Run(ArgumentReader reader)
    {
        string? artifact = null;
        string? authority = null;
        string? revocations = null;
        while (reader.Read())
            switch (reader.Current)
            {
                case "--authority": authority = reader.ReadText(); break;
                case "--revocations": revocations = reader.ReadText(); break;
                default:
                    artifact = artifact is null ? reader.Current : throw ArgumentReader.Unrecognized(reader.Current);
                    break;
            }

        if (artifact is null || authority is null)
            throw new CommandException(
                "usage: CyutieVM --verify-artifact <artifact> --authority <pem> [--revocations <crl>]");
        if (!File.Exists(artifact)) throw new CommandException($"There is no file at '{artifact}'.");

        var check = Authority.Load(authority, revocations).Check(InputModule.Read(artifact))
                    ?? throw new CommandException("the file publishes no watermark.");

        Console.WriteLine($"licensee        : {check.Licensee}");
        Console.WriteLine($"licence         : {check.Serial ?? "none"}");
        Console.WriteLine($"verdict         : {check.Refusal ?? "built under a licence the authority stands behind"}");

        return check.Refusal is null ? 0 : NotLicensed;
    }
}
