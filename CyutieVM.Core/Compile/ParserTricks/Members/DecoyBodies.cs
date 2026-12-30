using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;

namespace CyutieVM.Core.Compile.ParserTricks.Members;

/// <summary>Writes bodies that work something out from their arguments and that nothing runs.</summary>
internal static class DecoyBodies
{
    public static void Write(MethodDefinition method, Random draw)
    {
        method.CilMethodBody = Create(method, draw);
    }

    public static CilMethodBody Create(MethodDefinition method, Random draw)
    {
        var body = new CilMethodBody();
        var type = method.Signature!.ReturnType;
        var given = method.Parameters.FirstOrDefault(
            parameter => parameter.ParameterType.ToString() == type.ToString());
        var il = body.Instructions;
        if (IsNumber(type)) WriteNumber(il, method, type, draw);
        else if (given is not null) il.Add(CilOpCodes.Ldarg, given);
        else if (type.ElementType is ElementType.Void) il.Add(CilOpCodes.Nop);
        else if (type.IsValueType) WriteEmpty(body, type);
        else il.Add(CilOpCodes.Ldnull);

        il.Add(CilOpCodes.Ret);
        il.OptimizeMacros();

        return body;
    }

    private static void WriteNumber(
        CilInstructionCollection il, MethodDefinition method, TypeSignature type, Random draw)
    {
        il.Add(CilOpCodes.Ldc_I8, draw.NextInt64());
        foreach (var parameter in method.Parameters.Where(parameter => IsNumber(parameter.ParameterType)))
        {
            il.Add(CilOpCodes.Ldarg, parameter);
            il.Add(CilOpCodes.Conv_U8);
            il.Add(draw.Next(2) == 0 ? CilOpCodes.Xor : CilOpCodes.Add);
            il.Add(CilOpCodes.Ldc_I8, draw.NextInt64() | 1L);
            il.Add(CilOpCodes.Mul);
        }

        switch (type.ElementType)
        {
            case ElementType.I8 or ElementType.U8:
                break;
            case ElementType.Boolean:
                il.Add(CilOpCodes.Ldc_I8, (long)draw.Next());
                il.Add(CilOpCodes.Clt_Un);
                break;
            case ElementType.I or ElementType.U:
                il.Add(CilOpCodes.Conv_U);
                break;
            default:
                il.Add(CilOpCodes.Conv_I4);
                break;
        }
    }

    private static void WriteEmpty(CilMethodBody body, TypeSignature type)
    {
        var empty = new CilLocalVariable(type);
        body.LocalVariables.Add(empty);
        body.InitializeLocals = true;
        body.Instructions.Add(CilOpCodes.Ldloc, empty);
    }

    private static bool IsNumber(TypeSignature type)
    {
        return type.ElementType is ElementType.Boolean or ElementType.I4 or ElementType.U4 or ElementType.I8
            or ElementType.U8 or ElementType.I or ElementType.U;
    }
}
