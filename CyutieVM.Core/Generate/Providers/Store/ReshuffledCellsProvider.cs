using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Providers.Store;

/// <summary>
///     Keeps temporaries in decks of cells that are shuffled all the time. No temporary has an address and nothing says
///     where it is.
/// </summary>
internal sealed class ReshuffledCellsProvider : NamedTemporariesProvider
{
    public const string Name = "reshuffled-cells";

    private const string DealFactor = "deal-factor";
    private const string DealStep = "deal-step";
    private const string KeyFactor = "deal-key-factor";

    /// <summary>The price of moving one temporary and finding another.</summary>
    private const int Steps = 6;

    private const ulong DealDomain = 0x44_45_41_4C_57_4F_52_44UL;

    public override string Form => Name;

    protected override string KeptIn => "decks-beside-cells";

    protected override ulong Domain => 0x52_45_53_48_55_46_46_4CUL;

    public override FormChoice Choose(ulong seed, FormDescription chosenSoFar)
    {
        var words = new WordStream(seed, DealDomain);

        return new FormChoice(
            Requirement,
            Form,
            base.Choose(seed, chosenSoFar).Parameters
                .WithNumber(DealFactor, unchecked((long)(words.Next() | 1UL)))
                .WithNumber(DealStep, unchecked((long)(words.Next() | 1UL)))
                .WithNumber(KeyFactor, unchecked((long)(words.Next() | 1UL))));
    }

    protected override long CountNamed(WordStream words, long temporaries)
    {
        return temporaries;
    }

    protected override int CountSteps(long temporaries)
    {
        return Steps;
    }

    protected override ITemporaryWords DeclareTemporaries(
        IEngineTarget target, EngineBuild build, int temporaries, FormParameters parameters)
    {
        return new ShuffledDecks(
            target,
            build,
            temporaries,
            parameters.Number(DealFactor),
            parameters.Number(DealStep),
            parameters.Number(KeyFactor));
    }
}
