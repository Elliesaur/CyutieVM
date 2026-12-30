using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Generate.Forms;

/// <summary>Contains the values a Store form places and which of them conflict.</summary>
internal sealed class PlacementRequest
{
    public PlacementRequest(
        MeaningProgram program,
        IReadOnlyList<MeaningValue> values,
        IReadOnlyDictionary<MeaningValue, IReadOnlySet<MeaningValue>> interferes,
        IReadOnlyDictionary<MeaningValue, IReadOnlySet<int>> liveAt)
    {
        Program = program;
        Values = values;
        Interferes = interferes;
        LiveAt = liveAt;

        HashSet<MeaningValue> stated = [.. values];
        foreach (var (value, clashing) in interferes)
        {
            AssertRequested(stated, value, nameof(interferes));

            foreach (var other in clashing)
            {
                AssertRequested(stated, other, nameof(interferes));

                if (other == value)
                    throw new ArgumentException(
                        $"Value {value.Id} clashes with itself and no location can hold it.", nameof(interferes));

                if (!interferes.TryGetValue(other, out var back) || !back.Contains(value))
                    throw new ArgumentException(
                        $"The interference sets are inconsistent. Value {value.Id} clashes with value {other.Id} but "
                        + $"{other.Id} does not clash with {value.Id}.", nameof(interferes));
            }
        }

        foreach (var (value, positions) in liveAt)
        {
            AssertRequested(stated, value, nameof(liveAt));

            foreach (var position in positions)
                if (position < 0 || position >= program.Operations.Count)
                    throw new ArgumentOutOfRangeException(
                        nameof(liveAt), position, $"Value {value.Id} is live at an operation this program has none of.");
        }
    }

    public MeaningProgram Program { get; }

    public IReadOnlyList<MeaningValue> Values { get; }

    public IReadOnlyDictionary<MeaningValue, IReadOnlySet<MeaningValue>> Interferes { get; }

    /// <summary>Gets the positions in the program of the operations at which each value is live.</summary>
    public IReadOnlyDictionary<MeaningValue, IReadOnlySet<int>> LiveAt { get; }

    private static void AssertRequested(HashSet<MeaningValue> stated, MeaningValue value, string parameter)
    {
        if (value is null) throw new ArgumentException("A value in this request is null.", parameter);

        if (!stated.Contains(value))
            throw new ArgumentException(
                $"This request does not place value {value.Id} that the analysis refers to.", parameter);
    }
}
