using System.Text;
using CyutieVM.CommandLine;
using CyutieVM.Core;

namespace CyutieVM.Commands;

internal sealed record BuildIdentity(string Mark, Licence? Licence, KeySchedule Keys)
{
    private const string Anonymous = "anonymous";

    public static BuildIdentity Create(BuildArguments build)
    {
        var licence = LoadLicence(build);
        var licensee = licence is null ? null : Encoding.UTF8.GetString(licence.LicenseeId.Span);
        if (licensee is not null && build.Mark is { } given && given != licensee)
            throw new CommandException($"--mark '{given}' is not the licensee '{licensee}' the licence names.");

        var mark = licensee ?? build.Mark ?? Anonymous;

        // A written assembly uses the public development keys only when asked to.
        var keys = build.OutputPath is null || build.UseDevelopmentKeys
            ? KeySchedule.Development
            : build.Nonce is { } nonce
                ? CreateKeys(mark, nonce)
                : KeySchedule.ForNewBuild(Encoding.UTF8.GetBytes(mark));

        return new BuildIdentity(mark, licence, keys);
    }

    public static KeySchedule CreateKeys(string? mark, string nonce)
    {
        try
        {
            return KeySchedule.Reproducible(Encoding.UTF8.GetBytes(mark ?? Anonymous), Convert.FromHexString(nonce));
        }
        catch (FormatException)
        {
            throw new CommandException($"--nonce takes hexadecimal digits in pairs but '{nonce}' is not that.");
        }
    }

    private static Licence? LoadLicence(BuildArguments build)
    {
        if (build.LicencePath is null) return null;
        if (build.AuthorityPath is null)
            throw new CommandException("--licence needs --authority to give the certificates the licence is checked "
                + "against.");

        return Authority.Load(build.AuthorityPath, build.RevocationsPath)
            .LoadLicence(build.LicencePath, build.LicencePassword);
    }
}
