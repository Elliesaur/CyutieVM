using CyutieVM.CommandLine;
using CyutieVM.Core.Generate.Fingerprint;

namespace CyutieVM.Commands;

/// <summary>Compares the structure of two protected assemblies.</summary>
internal static class FingerprintCommand
{
    private const int Unreadable = 2;

    /// <summary>Returns 0 when the two differ and 1 when every measure matches.</summary>
    public static int Run(ArgumentReader reader)
    {
        List<string> paths = [];
        while (reader.Read()) paths.Add(reader.Current);
        if (paths.Count != 2) throw new CommandException("usage: CyutieVM --fingerprint <artifact> <artifact>");

        FingerprintReport left;
        FingerprintReport right;
        try
        {
            left = ArtifactFingerprint.Of(paths[0]);
            right = ArtifactFingerprint.Of(paths[1]);
        }
        catch (Exception refused) when (refused is IOException or BadImageFormatException or NotSupportedException)
        {
            Console.Error.WriteLine(refused.Message);

            return Unreadable;
        }

        return Compare(left, right);
    }

    private static int Compare(FingerprintReport left, FingerprintReport right)
    {
        var differing = left.Differs(right);

        Console.WriteLine($"left   {left.Assembly}");
        Console.WriteLine($"right  {right.Assembly}");
        Console.WriteLine();
        WriteRow("measure", "reads", "left", "right");
        foreach (var measure in FingerprintReport.Measures)
            WriteRow(
                measure, differing.Contains(measure) ? "DIFFERS" : "same",
                left.Summary(measure), right.Summary(measure));

        Console.WriteLine();
        WriteRow(
            "types declared", string.Empty,
            left.Tallied(FingerprintReport.TypeGraph), right.Tallied(FingerprintReport.TypeGraph));
        Console.WriteLine();
        Console.WriteLine($"{differing.Count} of {FingerprintReport.Measures.Count} measures differ.");

        if (differing.Count > 0) return 0;

        Console.Error.WriteLine("Every measure matches.");

        return 1;
    }

    private static void WriteRow(string measure, string verdict, object left, object right)
    {
        Console.WriteLine($"  {measure,-26} {verdict,-7} {left,-24} {right,-24}");
    }
}
