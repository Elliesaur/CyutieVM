using AsmResolver.PE.DotNet.Cil;
using Echo.Ast;

namespace CyutieVM.Core.Front.Ssa;

/// <summary>A phi of a converted join that became a select defined by a store in the head.</summary>
internal sealed class SelectedPhi
{
    internal SelectedPhi(
        SsaValue result,
        SsaValue whenTaken,
        SsaValue whenFallingThrough,
        CilInstruction store,
        InstructionExpression<CilInstruction> branch)
    {
        Result = result;
        WhenTaken = whenTaken;
        WhenFallingThrough = whenFallingThrough;
        Store = store;
        Branch = branch;
    }

    public SsaValue Result { get; }

    public SsaValue WhenTaken { get; }

    public SsaValue WhenFallingThrough { get; }

    /// <summary>Gets the store the pass made to be lowered as the select.</summary>
    public CilInstruction Store { get; }

    public InstructionExpression<CilInstruction> Branch { get; }
}
