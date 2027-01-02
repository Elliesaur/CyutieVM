using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Providers.Store;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Providers.Masking;

/// <summary>
///     Masks everything in memory for the run. What the build wrote is masked again when the program starts.
/// </summary>
internal sealed class FreshPaintProvider : ChainedProvider
{
    public const string Name = "fresh-paint";

    public override string Form => Name;

    protected override ulong Domain => 0x46_52_45_53_48_50_4E_54UL;

    protected override IReadOnlyList<LifetimeClass> RunKeyedClasses => StoredClasses.Every;

    protected override MaskChain ChooseChain(WordStream words)
    {
        return MaskChain.Choose(words);
    }
}
