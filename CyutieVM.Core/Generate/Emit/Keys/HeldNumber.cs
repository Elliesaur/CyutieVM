using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;

namespace CyutieVM.Core.Generate.Emit.Keys;

/// <summary>
///     Represents a number in a local of a body. A hidden one is only revealed where it is computed with because the
///     first code the runtime makes of a method keeps its locals on the stack.
/// </summary>
internal sealed class HeldNumber
{
    private readonly CilLocalVariable _local;
    private readonly KeepForm? _form;
    private readonly CilLocalVariable? _place;
    private readonly FieldDefinition? _blank;

    /// <summary>Initializes a number that is not hidden.</summary>
    public HeldNumber(CilLocalVariable local)
    {
        _local = local;
    }

    /// <summary>Initializes a hidden number. The blank field must stay zero.</summary>
    public HeldNumber(CilLocalVariable local, KeepForm form, CilLocalVariable place, FieldDefinition blank)
        : this(local)
    {
        _form = form;
        _place = place;
        _blank = blank;
    }

    public List<CilInstruction> Load()
    {
        List<CilInstruction> il = [new CilInstruction(CilOpCodes.Ldloc, _local)];
        if (_place is null) return il;

        // The volatile read keeps a better compiler from revealing the number once and keeping it in a register until
        // its last use.
        il.Add(new CilInstruction(CilOpCodes.Volatile));
        il.Add(new CilInstruction(CilOpCodes.Ldsfld, _blank));
        il.Add(new CilInstruction(CilOpCodes.Add));
        _form!.Show(il, _place);

        return il;
    }

    /// <summary>Lists the instructions that turn the value on the stack into the number and store it.</summary>
    public List<CilInstruction> Store()
    {
        List<CilInstruction> il = [];
        if (_place is not null) _form!.Hide(il, _place);
        il.Add(new CilInstruction(CilOpCodes.Stloc, _local));

        return il;
    }
}
