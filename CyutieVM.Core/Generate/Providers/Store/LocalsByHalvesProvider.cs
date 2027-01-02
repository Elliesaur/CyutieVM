using System.Numerics;
using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms;

namespace CyutieVM.Core.Generate.Providers.Store;

/// <summary>Keeps the low temporaries in locations of the host and every other location in cells.</summary>
internal sealed class LocalsByHalvesProvider : NamedTemporariesProvider
{
    public const string Name = "locals-by-halves-and-cells";

    private const int LeastLocals = 24;

    private const int LocalSpan = 25;

    public override string Form => Name;

    protected override string KeptIn => "halved-locals-beside-cells";

    protected override ulong Domain => 0x48_41_4C_56_45_53_4C_43UL;

    protected override long CountNamed(WordStream words, long temporaries)
    {
        if (temporaries < LeastLocals + 1)
            throw new FormCompositionException(
                $"The chosen Extent form bounds the temporary class at {temporaries} but this form names at least "
                + $"{LeastLocals} of them with room above them for one it keeps in a cell.");

        // The bound stays below the class size to give a temporary past the named run a cell of its own class.
        return Math.Min(LeastLocals + (long)(words.Next() % LocalSpan), temporaries - 1);
    }

    protected override int CountSteps(long temporaries)
    {
        return BitOperations.Log2(BitOperations.RoundUpToPowerOf2((ulong)temporaries));
    }

    protected override ITemporaryWords DeclareTemporaries(
        IEngineTarget target, EngineBuild build, int temporaries, FormParameters parameters)
    {
        return new HostVariables(target, build, temporaries);
    }
}
