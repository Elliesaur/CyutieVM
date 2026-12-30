using System.Text;
using CyutieVM.CommandLine;
using CyutieVM.Core.Generate.Drive;

namespace CyutieVM.Commands;

/// <summary>Generates engines without protecting a program and checks what they compute.</summary>
internal static class DriveEngineCommand
{
    public static int Run(ArgumentReader reader)
    {
        string? mark = null;
        var probes = EngineProbes.Every;
        List<string> nonces = [];
        while (reader.Read())
            switch (reader.Current)
            {
                case "--mark": mark = reader.ReadText(); break;
                case "--nonce": nonces.Add(reader.ReadText()); break;
                case "--probe": probes = [FindProbe(reader.ReadText())]; break;
                default: throw ArgumentReader.Unrecognized(reader.Current);
            }

        if (nonces.Count == 0) throw new CommandException(DescribeUsage());

        var seeds = nonces.Select(nonce => BuildIdentity.CreateKeys(mark, nonce).DiversificationSeed).ToList();

        var isSound = true;
        foreach (var probe in probes) isSound &= Check(probe, seeds);

        return isSound ? 0 : 1;
    }

    private static bool Check(EngineProbe probe, IReadOnlyList<ulong> seeds)
    {
        var isSound = true;
        Console.WriteLine($"probes  : {probe.Name}, {probe.Purpose}");
        foreach (var reading in ProbeSweep.Of(probe, seeds))
        {
            foreach (var line in reading.Lines) Console.WriteLine(line);

            Console.WriteLine();
            isSound &= reading.Verdict.StartsWith("sound", StringComparison.Ordinal);
        }

        return isSound;
    }

    private static EngineProbe FindProbe(string name)
    {
        return EngineProbes.Named(name) ?? throw new CommandException($"no probe is named '{name}'.");
    }

    private static string DescribeUsage()
    {
        var usage = new StringBuilder(
            "usage: CyutieVM --drive-engine --mark <id> --nonce <hex> [--nonce <hex> ...] [--probe NAME]");
        foreach (var probe in EngineProbes.Every)
            usage.AppendLine().Append($"probe   : {probe.Name} reads {probe.Purpose}");

        return usage.ToString();
    }
}
