namespace CyutieVM.Core.Generate.Providers.Masking;

/// <summary>
///     Stores a value whose halves mask each other in turn. Two values stored at one location do not show how they
///     differ.
/// </summary>
internal sealed class HalvesOverHalvesProvider : ChainedProvider
{
    public const string Name = "halves-over-halves";

    public override string Form => Name;

    protected override ulong Domain => 0x48_41_4C_56_4F_56_45_52UL;

    protected override MaskChain ChooseChain(WordStream words)
    {
        return MaskChain.ChooseMixes(words);
    }
}
