using AsmResolver.DotNet;
using AsmResolver.DotNet.Collections;
using AsmResolver.PE.DotNet.Cil;

namespace CyutieVM.Core.Generate.Emit;

/// <summary>
/// Represents a field that stores an engine location: a static field of its holder or a field of its state object.
/// </summary>
internal sealed class EngineField
{
    public EngineField(FieldDefinition field, bool housed)
    {
        Field = field;
        IsInObject = housed;
    }

    public FieldDefinition Field { get; }

    /// <summary>
    /// Gets whether the field belongs to the state object. A body receives that object as a parameter.
    /// </summary>
    public bool IsInObject { get; }

    public void Read(List<CilInstruction> code, Parameter? state)
    {
        if (!IsInObject)
        {
            code.Add(new CilInstruction(CilOpCodes.Ldsfld, Field));

            return;
        }

        code.Add(new CilInstruction(CilOpCodes.Ldarg, state ?? throw new InvalidOperationException("No state object is passed.")));
        code.Add(new CilInstruction(CilOpCodes.Ldfld, Field));
    }
}
