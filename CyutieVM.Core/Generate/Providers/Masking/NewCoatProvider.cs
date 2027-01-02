using CyutieVM.Core.Generate.Forms;

namespace CyutieVM.Core.Generate.Providers.Masking;

/// <summary>
///     Stores a value through a random chain of steps and gives a temporary another mask on top each time it is read or
///     written.
/// </summary>
internal sealed class NewCoatProvider : ChainedProvider
{
    public const string Name = "new-coat-every-time";

    public const string CoatFactor = "coat-factor";
    public const string CoatStep = "coat-step";

    private const ulong CoatDomain = 0x43_4F_41_54_57_4F_52_44UL;

    public override string Form => Name;

    public override bool Recoats => true;

    protected override ulong Domain => 0x4E_45_57_43_4F_41_54_53UL;

    public override FormChoice Choose(ulong seed, FormDescription chosenSoFar)
    {
        var words = new WordStream(seed, CoatDomain);

        return new FormChoice(
            Requirement,
            Form,
            base.Choose(seed, chosenSoFar).Parameters
                .WithNumber(CoatFactor, unchecked((long)(words.Next() | 1UL)))
                .WithNumber(CoatStep, unchecked((long)(words.Next() | 1UL))));
    }

    protected override MaskChain ChooseChain(WordStream words)
    {
        return MaskChain.Choose(words);
    }
}
