namespace CyutieVM.Core.Generate.Providers.Masking;

/// <summary>Stores a value through a random chain of steps. Every class of every storage has its own.</summary>
internal sealed class ChainPerSiteProvider : ChainedProvider
{
    public const string Name = "chain-per-site";

    public override string Form => Name;

    protected override ulong Domain => 0x43_48_41_49_4E_53_49_54UL;

    protected override MaskChain ChooseChain(WordStream words)
    {
        return MaskChain.Choose(words);
    }
}
