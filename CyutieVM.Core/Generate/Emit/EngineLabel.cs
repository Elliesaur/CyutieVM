namespace CyutieVM.Core.Generate.Emit;

/// <summary>Identifies a control flow destination.</summary>
internal sealed class EngineLabel
{
    public EngineLabel(int ordinal)
    {
        if (ordinal < 0)
            throw new ArgumentOutOfRangeException(nameof(ordinal), ordinal, "A label is created at a position.");

        Ordinal = ordinal;
    }

    public int Ordinal { get; }

    public override string ToString()
    {
        return $"label {Ordinal}";
    }
}
