using AsmResolver.PE.DotNet.Cil;

namespace CyutieVM.Core.Compile.Calls;

/// <summary>Represents one value on the analysis stack: its type and the instruction that pushed it.</summary>
internal sealed class TypeFlowSlot
{
    public TypeFlowSlot(int? typeId, CilInstruction? origin)
    {
        TypeId = typeId;
        Origin = origin;
    }

    public int? TypeId { get; }

    /// <summary>Gets the instruction that pushed the value or <c>null</c> when the stack was empty.</summary>
    public CilInstruction? Origin { get; }

    public bool IsNull => Origin?.OpCode.Code == CilCode.Ldnull;
}
