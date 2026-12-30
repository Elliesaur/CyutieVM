using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.ControlFlow;
using CyutieVM.Core.Front.Ssa;
using Echo.Ast;

namespace CyutieVM.Core.Passes.Analyses;

/// <summary>The stores and defining expressions of a method's SSA values and the block of each instruction.</summary>
internal sealed class StoreDefinitions
{
    internal StoreDefinitions(
        IReadOnlyDictionary<CilInstruction, SsaValue> definedBy,
        IReadOnlyDictionary<CilInstruction, Block> blockOf,
        IReadOnlyDictionary<SsaValue, InstructionExpression<CilInstruction>> definingExpression,
        IReadOnlySet<CilInstruction> unmodelledStores)
    {
        DefinedBy = definedBy;
        BlockOf = blockOf;
        DefiningExpression = definingExpression;
        UnmodelledStores = unmodelledStores;
    }

    public IReadOnlyDictionary<CilInstruction, SsaValue> DefinedBy { get; }

    public IReadOnlyDictionary<CilInstruction, Block> BlockOf { get; }

    public IReadOnlyDictionary<SsaValue, InstructionExpression<CilInstruction>> DefiningExpression { get; }

    /// <summary>Gets the stores to a variable that is not a CIL local or parameter slot.</summary>
    public IReadOnlySet<CilInstruction> UnmodelledStores { get; }
}
