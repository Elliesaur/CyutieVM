using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace CyutieVM.Core.Generate.Fingerprint;

/// <summary>
/// Contains one artifact's five structural readings and determines which of them another artifact changed.
/// </summary>
internal sealed class FingerprintReport
{
    /// <summary>The measure covering each type's base, its interfaces and the arity of its members.</summary>
    public const string TypeGraph = "type graph";

    /// <summary>The measure covering the multiset of signatures over every method the module declares.</summary>
    public const string MethodSignatures = "method signature multiset";

    /// <summary>The measure covering what state each type holds.</summary>
    public const string StateFieldLayout = "state field layout";

    /// <summary>The measure covering the mapping from a head to a routine.</summary>
    public const string DispatchForm = "dispatch form";

    /// <summary>
    /// The measure covering the field positions and widths that a head and its operands are decoded at.
    /// </summary>
    public const string InstructionEncoding = "instruction encoding";

    /// <summary>The reading used when the artifact contains nothing the measure counts.</summary>
    public const string Absent = "none";

    private const int DigestWidth = 8;

    private readonly IReadOnlyDictionary<string, string> _readings;

    public FingerprintReport(string assembly, IReadOnlyDictionary<string, string> readings)
    {
        Assembly = assembly;
        _readings = readings;

        foreach (var measure in Measures)
            if (!readings.ContainsKey(measure))
                throw new ArgumentException($"Nothing was read for the {measure}.", nameof(readings));
    }

    /// <summary>Gets the five measures in report order.</summary>
    public static IReadOnlyList<string> Measures { get; } =
        [TypeGraph, MethodSignatures, StateFieldLayout, DispatchForm, InstructionEncoding];

    public string Assembly { get; }

    public string Reading(string measure)
    {
        return _readings.TryGetValue(measure, out var reading)
            ? reading
            : throw new ArgumentException($"Nothing was read for the {measure}.", nameof(measure));
    }

    public string Summary(string measure)
    {
        var reading = Reading(measure);
        var entries = reading == Absent ? 0 : reading.Split('\n').Length;
        var digest = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(reading)));

        return $"{entries.ToString(CultureInfo.InvariantCulture),6} entries  {digest[..DigestWidth]}";
    }

    /// <summary>Returns the sum of the tallies of one measure.</summary>
    public int Tallied(string measure)
    {
        var reading = Reading(measure);
        if (reading == Absent) return 0;

        var tallied = 0;
        foreach (var line in reading.Split('\n'))
        {
            var at = line.IndexOf(" * ", StringComparison.Ordinal);
            if (at > 0 && int.TryParse(line[..at], out var counted)) tallied += counted;
        }

        return tallied;
    }

    public IReadOnlyList<string> Differs(FingerprintReport other)
    {
        return
        [
            .. Measures.Where(measure => !string.Equals(Reading(measure), other.Reading(measure), StringComparison.Ordinal))
        ];
    }
}
