using AsmResolver.DotNet;
using AsmResolver.DotNet.Collections;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;

namespace CyutieVM.Core.Compile.Shaping.Engine;

/// <summary>Chooses the values an expression written into a body is allowed to read.</summary>
internal static class WholeParameters
{
    public static (Parameter First, Parameter Second)? Choose(MethodDefinition method)
    {
        List<Parameter> whole = [];
        foreach (var parameter in method.Parameters)
            if (IsWhole(parameter))
                whole.Add(parameter);

        return whole.Count switch
        {
            0 => null,
            1 => (whole[0], whole[0]),
            _ => (whole[0], whole[1])
        };
    }

    public static IReadOnlyList<CilInstruction> Read(Parameter parameter)
    {
        List<CilInstruction> read = [new(CilOpCodes.Ldarg, parameter)];
        if (parameter.ParameterType.ElementType is not (ElementType.I8 or ElementType.U8))
            read.Add(new CilInstruction(CilOpCodes.Conv_U8));

        return read;
    }

    public static bool IsWhole(Parameter parameter)
    {
        return parameter.ParameterType.ElementType is ElementType.I1 or ElementType.U1
            or ElementType.I2 or ElementType.U2 or ElementType.I4 or ElementType.U4
            or ElementType.I8 or ElementType.U8 or ElementType.I or ElementType.U;
    }
}
