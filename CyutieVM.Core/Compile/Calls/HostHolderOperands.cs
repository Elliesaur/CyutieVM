using System.Globalization;

namespace CyutieVM.Core.Compile.Calls;

/// <summary>Identifies the operands of one host call that need a holder for the host.</summary>
internal sealed record HostHolderOperands
{
    private const char PositionSeparator = ':';

    public static HostHolderOperands None { get; } = new();

    /// <summary>Gets the type of each holder by parameter position.</summary>
    public IReadOnlyDictionary<int, int> ByPosition { get; init; } = new Dictionary<int, int>();

    public bool IsEmpty => ByPosition.Count == 0;

    /// <summary>Gets the part of a host call's identity this contributes.</summary>
    public string Signature =>
        string.Join(ExternalMethodRef.ParameterSeparator, ByPosition
            .OrderBy(pair => pair.Key)
            .Select(pair => string.Create(CultureInfo.InvariantCulture,
                $"{pair.Key}{PositionSeparator}{pair.Value}")));

    public static HostHolderOperands Read(string signature)
    {
        if (signature.Length == 0) return None;

        var byPosition = new Dictionary<int, int>();
        foreach (var entry in signature.Split(ExternalMethodRef.ParameterSeparator))
        {
            var split = entry.IndexOf(PositionSeparator, StringComparison.Ordinal);
            if (split <= 0) continue;

            if (int.TryParse(entry[..split], NumberStyles.Integer, CultureInfo.InvariantCulture, out var position)
                && int.TryParse(entry[(split + 1)..], NumberStyles.Integer, CultureInfo.InvariantCulture,
                    out var typeId))
                byPosition[position] = typeId;
        }

        return byPosition.Count == 0 ? None : new HostHolderOperands { ByPosition = byPosition };
    }
}
