using CyutieVM.Core.Select.Lowering.Terminators;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.EGraph;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Front.ControlFlow;
using CyutieVM.Core.Front.Ssa;

namespace CyutieVM.Core.Select.Lowering;

internal sealed class BlockCode
{
    public required EGraph.EGraph Graph { get; init; }

    public required Block Block { get; init; }

    /// <summary>Gets the instructions kept whole. A stored node refers to one by index.</summary>
    public InstructionTable InstructionTable { get; init; } = new();

    public required IReadOnlyDictionary<SsaValue, EClassId> Inputs { get; init; }

    public required IReadOnlyDictionary<SsaValue, EClassId> Outputs { get; init; }

    public required EClassId? ReturnValue { get; init; }

    public required EClassId Effect { get; init; }

    public IReadOnlyDictionary<EClassId, CilInstruction> Provenance { get; init; } =
        new Dictionary<EClassId, CilInstruction>();

    /// <summary>Gets the comparisons whose constant difference is written in this block's IL.</summary>
    public IReadOnlySet<EClassId> ConstantDifferences { get; init; } = new HashSet<EClassId>();

    public CompareBranch? CompareBranch { get; init; }

    public bool Raises { get; init; }

    /// <summary>Gets the raise mask of a <c>throw</c>. It is <c>null</c> for a <c>rethrow</c>.</summary>
    public long? RaiseMask { get; init; }

    /// <summary>Gets the mask a throw reads from its object when the type is not proved.</summary>
    public EClassId? RaiseMaskValue { get; init; }

    /// <summary>Gets the host's name for the thrown type. It is <c>null</c> where no instruction states one.</summary>
    public string? RaiseType { get; init; }

    public bool Rethrows { get; init; }

    public EClassId? SwitchIndex { get; init; }

    public EClassId? RaiseValue { get; init; }

    public TailTransfer? TailTransfer { get; init; }

    public BlockTerminator Terminator =>
        TailTransfer is { } transfer ? new BlockTerminator.Transfers(transfer)
        : Rethrows ? new BlockTerminator.Rethrows()
        : Raises ? new BlockTerminator.Raises(RaiseValue, RaiseMask, RaiseMaskValue, RaiseType)
        : SwitchIndex is { } index ? new BlockTerminator.Switches(index)
        : Block.Successors.Count == 0 ? new BlockTerminator.Returns(ReturnValue)
        : new BlockTerminator.FallsThrough();
}
