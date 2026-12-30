using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Collections;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Values;

namespace CyutieVM.Core.Front.Cil;

internal static class WidthInference
{
    private static readonly HashSet<CilCode> IntegerOnlyOps =
    [
        CilCode.And, CilCode.Or, CilCode.Xor, CilCode.Shl, CilCode.Shr, CilCode.Shr_Un,
        CilCode.Not
    ];

    private static readonly HashSet<CilCode> NeverFloatResults =
    [
        CilCode.Ldc_I8, CilCode.Ldnull, CilCode.Ldstr, CilCode.Ldlen,
        CilCode.Ceq, CilCode.Cgt, CilCode.Cgt_Un, CilCode.Clt, CilCode.Clt_Un,
        CilCode.And, CilCode.Or, CilCode.Xor, CilCode.Not, CilCode.Shl, CilCode.Shr, CilCode.Shr_Un,
        CilCode.Conv_I1, CilCode.Conv_I2, CilCode.Conv_I4, CilCode.Conv_I8, CilCode.Conv_I,
        CilCode.Conv_U1, CilCode.Conv_U2, CilCode.Conv_U4, CilCode.Conv_U8, CilCode.Conv_U,
        CilCode.Conv_Ovf_I1, CilCode.Conv_Ovf_I2, CilCode.Conv_Ovf_I4, CilCode.Conv_Ovf_I8,
        CilCode.Conv_Ovf_I, CilCode.Conv_Ovf_U1, CilCode.Conv_Ovf_U2, CilCode.Conv_Ovf_U4,
        CilCode.Conv_Ovf_U8, CilCode.Conv_Ovf_U,
        CilCode.Conv_Ovf_I1_Un, CilCode.Conv_Ovf_I2_Un, CilCode.Conv_Ovf_I4_Un, CilCode.Conv_Ovf_I8_Un,
        CilCode.Conv_Ovf_I_Un, CilCode.Conv_Ovf_U1_Un, CilCode.Conv_Ovf_U2_Un, CilCode.Conv_Ovf_U4_Un,
        CilCode.Conv_Ovf_U8_Un, CilCode.Conv_Ovf_U_Un,
        CilCode.Newobj, CilCode.Newarr, CilCode.Box, CilCode.Isinst, CilCode.Castclass,
        CilCode.Ldftn, CilCode.Ldvirtftn, CilCode.Ldtoken, CilCode.Ldsflda, CilCode.Ldflda,
        CilCode.Ldloca, CilCode.Ldarga, CilCode.Localloc, CilCode.Sizeof, CilCode.Arglist,
        CilCode.Ldelem_I1, CilCode.Ldelem_I2, CilCode.Ldelem_I4, CilCode.Ldelem_I8, CilCode.Ldelem_I,
        CilCode.Ldelem_U1, CilCode.Ldelem_U2, CilCode.Ldelem_U4, CilCode.Ldelem_Ref,
        CilCode.Ldind_I1, CilCode.Ldind_I2, CilCode.Ldind_I4, CilCode.Ldind_I8, CilCode.Ldind_I,
        CilCode.Ldind_U1, CilCode.Ldind_U2, CilCode.Ldind_U4, CilCode.Ldind_Ref
    ];

    public static bool ProvablyNotFloat(CilInstruction instruction)
    {
        if (instruction.IsLdcI4() || NeverFloatResults.Contains(instruction.OpCode.Code)) return true;

        if (instruction.IsLdloc())
            return instruction.Operand is CilLocalVariable local && !WidthOf(local.VariableType).IsFloatingPoint();

        if (instruction.IsLdarg())
            return instruction.Operand is Parameter parameter && !WidthOf(parameter.ParameterType).IsFloatingPoint();

        return instruction.OpCode.Code switch
        {
            CilCode.Ldfld or CilCode.Ldsfld => !FieldWidth(instruction).IsFloatingPoint(),
            CilCode.Call or CilCode.Callvirt => instruction.Operand is IMethodDescriptor callee
                                                && !ReturnWidth(callee).IsFloatingPoint(),
            _ => false
        };
    }

    public static Width WidthOf(TypeSignature? type)
    {
        if (type is null) return Width.Int64;

        return type.ElementType switch
        {
            ElementType.I1 or ElementType.U1 or ElementType.I2 or ElementType.U2
                or ElementType.I4 or ElementType.U4 or ElementType.Boolean or ElementType.Char => Width.Int32,
            ElementType.R4 => Width.Single,
            ElementType.R8 => Width.Double,
            _ => Width.Int64
        };
    }

    public static bool IsFloatingPoint(this Width width)
    {
        return width is Width.Single or Width.Double;
    }

    public static Width CombineWidth(Width a, Width b)
    {
        return a == Width.Int32 && b == Width.Int32 ? Width.Int32 : Width.Int64;
    }

    public static Width FieldWidth(CilInstruction ins)
    {
        return ins.Operand is IFieldDescriptor { Signature: { } sig } ? WidthOf(sig.FieldType) : Width.Int64;
    }

    public static Width ReturnWidth(IMethodDescriptor callee)
    {
        if (callee.Signature is not { } signature) return Width.Int64;

        var owner = callee.DeclaringType is TypeSpecification { Signature: GenericInstanceTypeSignature generic }
            ? generic
            : null;
        var arguments = (callee as MethodSpecification)?.Signature;
        var returned = owner is null && arguments is null
            ? signature.ReturnType
            : signature.ReturnType.InstantiateGenericTypes(new GenericContext(owner, arguments));

        return WidthOf(returned);
    }

    public static bool HasFloatOperandOnIntegerOp(CilCode code, ReadOnlySpan<Width> operandWidths)
    {
        if (!IntegerOnlyOps.Contains(code)) return false;
        foreach (var w in operandWidths)
            if (w.IsFloatingPoint())
                return true;
        return false;
    }

    public static void RefuseFloatOperandOnIntegerOp(CilInstruction ins, ReadOnlySpan<Width> operandWidths,
        Func<CilInstruction?, string, Exception> unsupported)
    {
        if (HasFloatOperandOnIntegerOp(ins.OpCode.Code, operandWidths))
            throw unsupported(ins,
                $"{ins.OpCode.Code} over a floating-point operand is not supported (an integer-only op cannot be "
                + $"applied to a Float-width value).");
    }

    public static ConvSpec? ConvOf(CilCode code, Width sourceWidth)
    {
        return code switch
        {
            CilCode.Conv_I1 => new ConvSpec(8, true, Width.Int32),
            CilCode.Conv_U1 => new ConvSpec(8, false, Width.Int32),
            CilCode.Conv_I2 => new ConvSpec(16, true, Width.Int32),
            CilCode.Conv_U2 => new ConvSpec(16, false, Width.Int32),
            CilCode.Conv_I4 => new ConvSpec(32, true, Width.Int32),
            CilCode.Conv_U4 => new ConvSpec(32, true, Width.Int32),

            // Zero extension masks a 32-bit source and leaves a 64-bit or native one as it is.
            CilCode.Conv_U8 or CilCode.Conv_U => sourceWidth == Width.Int32
                ? new ConvSpec(32, false, Width.Int64)
                : new ConvSpec(null, false, Width.Int64),

            // Signed widening is the identity because Int32 values are kept sign extended.
            CilCode.Conv_I8 or CilCode.Conv_I => new ConvSpec(null, false, Width.Int64),
            _ => null
        };
    }

    /// <summary>
    ///     Returns <c>true</c> for a signed truncation at an int32 boundary, <c>false</c> for an unsigned one and
    ///     <c>null</c> for none.
    /// </summary>
    public static bool? BoundaryTruncateSigned(TypeSignature targetType, Width sourceWidth)
    {
        if (WidthOf(targetType) != Width.Int32) return null;
        if (IsUnsignedNarrow(targetType)) return false;
        return sourceWidth == Width.Int64 ? true : null;
    }

    public static TypeSignature? CallParamType(IMethodDescriptor callee, int argIndex)
    {
        return callee.Signature is { } signature ? CallParamType(signature, argIndex) : null;
    }

    public static TypeSignature? CallParamType(MethodSignature signature, int argIndex)
    {
        var paramIndex = signature.HasThis ? argIndex - 1 : argIndex;
        return paramIndex >= 0 && paramIndex < signature.ParameterTypes.Count
            ? signature.ParameterTypes[paramIndex]
            : null;
    }

    private static bool IsUnsignedNarrow(TypeSignature type)
    {
        return type.ElementType is ElementType.U1 or ElementType.U2 or ElementType.Char;
    }
}
