using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using ElementType = AsmResolver.PE.DotNet.Metadata.Tables.ElementType;

namespace CyutieVM.Core.Compile.Depth;

/// <summary>Replaces an offloaded calc's injected body with a call into the level it runs at.</summary>
internal static class CalcOffloadRewrite
{
    /// <summary>Points each offloaded calc's body at the level in the order the build named them.</summary>
    public static void Apply(
        IReadOnlyList<MethodDefinition> bodies, MethodDefinition enter, ITypeDefOrRef word)
    {
        for (var ordinal = 0; ordinal < bodies.Count; ordinal++)
        {
            var calc = bodies[ordinal];
            var signature = calc.Signature
                            ?? throw new NotSupportedException(
                                $"'{calc.FullName}' has no signature and its body cannot be pointed at a level.");

            var body = new CilMethodBody();
            var il = body.Instructions;

            il.Add(CilOpCodes.Ldc_I4, ordinal);
            il.Add(CilOpCodes.Ldc_I4, signature.ParameterTypes.Count);
            il.Add(CilOpCodes.Newarr, word);

            for (var i = 0; i < signature.ParameterTypes.Count; i++)
            {
                il.Add(CilOpCodes.Dup);
                il.Add(CilOpCodes.Ldc_I4, i);
                il.Add(CilOpCodes.Ldarg, calc.Parameters[i]);
                if (Widening(signature.ParameterTypes[i].ElementType) is { } widen) il.Add(widen);
                il.Add(CilOpCodes.Stelem_I8);
            }

            il.Add(CilOpCodes.Call, enter);
            if (Narrowing(signature.ReturnType.ElementType) is { } narrow) il.Add(narrow);
            il.Add(CilOpCodes.Ret);

            il.CalculateOffsets();
            calc.CilMethodBody = body;
        }
    }

    private static CilOpCode? Widening(ElementType element)
    {
        return element switch
        {
            ElementType.I4 => CilOpCodes.Conv_I8,
            ElementType.U4 or ElementType.Boolean => CilOpCodes.Conv_U8,
            _ => null
        };
    }

    private static CilOpCode? Narrowing(ElementType element)
    {
        return element switch
        {
            ElementType.I4 or ElementType.Boolean => CilOpCodes.Conv_I4,
            ElementType.U4 => CilOpCodes.Conv_U4,
            _ => null
        };
    }
}
