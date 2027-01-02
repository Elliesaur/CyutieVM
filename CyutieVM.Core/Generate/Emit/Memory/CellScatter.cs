using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Crypto.Primitives;
using CyutieVM.Core.Generate.Emit.Host;
using CyutieVM.Core.Generate.Forms;

namespace CyutieVM.Core.Generate.Emit.Memory;

/// <summary>Gives the numbers in the arrays other places in each run. They stay inside groups of one size.</summary>
internal abstract class CellScatter
{
    /// <summary>The bits that name a cell inside its group.</summary>
    protected const int GroupBits = 9;

    protected const int WordBits = 64;

    private const int Group = 1 << GroupBits;

    private readonly ulong _seed;

    protected CellScatter(IlTarget target, ulong seed)
    {
        Target = target;
        _seed = seed;
    }

    protected IlTarget Target { get; }

    public static CellScatter? Create(IlTarget target, CellPlaces places, ulong seed)
    {
        return places switch
        {
            CellPlaces.Turned => new TurnedCells(target, seed),
            CellPlaces.Shuffled => new ShuffledCells(target, seed),
            _ => null
        };
    }

    /// <summary>Returns how many locations an array needs for all its groups to be whole.</summary>
    public static int RoundToGroups(int locations)
    {
        return (locations + Group - 1) / Group * Group;
    }

    /// <summary>Returns the instructions that swap the index on the stack with the one this run uses for it.</summary>
    public abstract IEnumerable<CilInstruction> Places();

    /// <summary>Adds the drawing of the pattern to the end of an initializer.</summary>
    public void AddOpening(CilInstructionCollection code, IMethodDescriptor? draws)
    {
        var factor = Draw(nameof(AddOpening)) | 1UL;
        code.InsertRange(
            code.Count - 1,
            [
                draws is not null
                    ? new CilInstruction(CilOpCodes.Call, draws)
                    : new CilInstruction(CilOpCodes.Ldc_I8, unchecked((long)SeededRandom.Hash(_seed, factor))),
                new CilInstruction(CilOpCodes.Ldc_I8, unchecked((long)factor)),
                new CilInstruction(CilOpCodes.Mul),
                .. Keep()
            ]);
    }

    /// <summary>Returns the instructions that keep a number drawn for the run.</summary>
    protected abstract IEnumerable<CilInstruction> Keep();

    protected ulong Draw(string purpose)
    {
        return SeededRandom.Hash(_seed, purpose);
    }
}
