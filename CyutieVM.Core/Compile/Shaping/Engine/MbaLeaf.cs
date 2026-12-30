using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Collections;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Generate.Emit.Analysis;

namespace CyutieVM.Core.Compile.Shaping.Engine;

/// <summary>One value an expression is written over at the width of the expression.</summary>
internal sealed class MbaLeaf
{
    private readonly CilLocalVariable? _local;
    private readonly Parameter? _parameter;
    private readonly StackWidth _natural;
    private readonly StackWidth _wanted;

    private MbaLeaf(CilLocalVariable? local, Parameter? parameter, StackWidth natural, StackWidth wanted)
    {
        _local = local;
        _parameter = parameter;
        _natural = natural;
        _wanted = wanted;
    }

    public static MbaLeaf Of(CilLocalVariable local, StackWidth natural, StackWidth wanted)
    {
        return new MbaLeaf(local, null, natural, wanted);
    }

    public static MbaLeaf Of(Parameter parameter, StackWidth natural, StackWidth wanted)
    {
        return new MbaLeaf(null, parameter, natural, wanted);
    }

    /// <summary>Appends the instructions that leave the value on the stack at the width wanted.</summary>
    public void Load(List<CilInstruction> into)
    {
        into.Add(_local is not null
            ? new CilInstruction(CilOpCodes.Ldloc, _local)
            : new CilInstruction(CilOpCodes.Ldarg, _parameter));

        if (_natural is StackWidth.Narrow && _wanted is StackWidth.Wide)
            into.Add(new CilInstruction(CilOpCodes.Conv_I8));
        else if (_natural is StackWidth.Wide && _wanted is StackWidth.Narrow)
            into.Add(new CilInstruction(CilOpCodes.Conv_I4));
    }
}
