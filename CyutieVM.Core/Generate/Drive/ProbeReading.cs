namespace CyutieVM.Core.Generate.Drive;

/// <summary>The forms one draw chose and the value its engine returned for a probe.</summary>
internal sealed class ProbeReading
{
    public required string Probe { get; init; }

    public required ulong Seed { get; init; }

    /// <summary>Gets the activation nesting depth the programs need.</summary>
    public int Bound { get; init; }

    public IReadOnlyList<string> Forms { get; init; } = [];

    public IReadOnlyList<string> Placements { get; init; } = [];

    public string Result { get; init; } = "nothing ran";

    /// <summary>Gets how this reading compares with what the programs compute.</summary>
    public required string Verdict { get; init; }

    /// <summary>Gets why the engine could not be written or <c>null</c> if it was written.</summary>
    public string? Refused { get; init; }

    /// <summary>Gets the count of each reason the drive declined something.</summary>
    public IReadOnlyList<string> Declined { get; init; } = [];

    /// <summary>Gets what the host read back through the faces or <c>null</c> if it reached none.</summary>
    public string? Stored { get; init; }

    public IReadOnlyList<string> Lines
    {
        get
        {
            List<string> lines =
            [
                $"probe   : {Probe}",
                $"seed    : 0x{Seed:X16}",
                $"verdict : {Verdict}"
            ];

            if (Refused is { } why)
            {
                lines.Add($"refused : {why}");

                return lines;
            }

            lines.Add($"returned: {Result}");
            if (Stored is { } read) lines.Add($"carried : {read}");

            lines.Add($"bound   : {Bound} activations");
            foreach (var form in Forms) lines.Add($"form    : {form}");

            foreach (var placed in Placements) lines.Add($"placed  : {placed}");

            foreach (var declined in Declined) lines.Add($"declined: {declined}");

            return lines;
        }
    }
}
