namespace CyutieVM.Core.Generate.Forms;

/// <summary>Contains the refusals from reading one Masking form over one Seed form.</summary>
internal sealed class RelationReading
{
    public RelationReading(FormChoice seed, IReadOnlyList<string> refusals)
    {
        Seed = seed;
        Refusals = refusals;
    }

    public FormChoice Seed { get; }

    public IReadOnlyList<string> Refusals { get; }
}
