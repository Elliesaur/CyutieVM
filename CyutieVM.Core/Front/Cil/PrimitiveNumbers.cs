using System.Reflection;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;

namespace CyutieVM.Core.Front.Cil;

/// <summary>Gives the instructions that implement the static interface members of primitive numbers.</summary>
internal static class PrimitiveNumbers
{
    private static readonly Dictionary<ElementType, Type> Types = new()
    {
        [ElementType.I1] = typeof(sbyte), [ElementType.U1] = typeof(byte), [ElementType.I2] = typeof(short),
        [ElementType.U2] = typeof(ushort), [ElementType.Char] = typeof(char), [ElementType.I4] = typeof(int),
        [ElementType.U4] = typeof(uint), [ElementType.I8] = typeof(long), [ElementType.U8] = typeof(ulong),
        [ElementType.R4] = typeof(float), [ElementType.R8] = typeof(double), [ElementType.I] = typeof(nint),
        [ElementType.U] = typeof(nuint)
    };

    public static List<(CilOpCode OpCode, object? Operand)>? FindReplacement(ElementType element, string member)
    {
        if (!Types.TryGetValue(element, out var type)) return null;

        var floating = element is ElementType.R4 or ElementType.R8;
        var unsigned = element is ElementType.U1 or ElementType.U2 or ElementType.Char or ElementType.U4
            or ElementType.U8 or ElementType.U;
        var (narrow, checkedNarrow) = Narrowing(element);

        List<(CilOpCode, object?)>? Arithmetic(CilOpCode plain, CilOpCode signedChecked, CilOpCode unsignedChecked,
            bool isChecked)
        {
            if (!isChecked || floating) return Narrowed([(plain, null)], narrow);

            return Narrowed([(unsigned ? unsignedChecked : signedChecked, null)], checkedNarrow);
        }

        List<(CilOpCode, object?)>? Bitwise(CilOpCode operation)
        {
            return floating ? null : Narrowed([(operation, null)], narrow);
        }

        return member switch
        {
            "op_Addition" => Arithmetic(CilOpCodes.Add, CilOpCodes.Add_Ovf, CilOpCodes.Add_Ovf_Un, false),
            "op_CheckedAddition" => Arithmetic(CilOpCodes.Add, CilOpCodes.Add_Ovf, CilOpCodes.Add_Ovf_Un, true),
            "op_Subtraction" => Arithmetic(CilOpCodes.Sub, CilOpCodes.Sub_Ovf, CilOpCodes.Sub_Ovf_Un, false),
            "op_CheckedSubtraction" => Arithmetic(CilOpCodes.Sub, CilOpCodes.Sub_Ovf, CilOpCodes.Sub_Ovf_Un, true),
            "op_Multiply" => Arithmetic(CilOpCodes.Mul, CilOpCodes.Mul_Ovf, CilOpCodes.Mul_Ovf_Un, false),
            "op_CheckedMultiply" => Arithmetic(CilOpCodes.Mul, CilOpCodes.Mul_Ovf, CilOpCodes.Mul_Ovf_Un, true),
            "op_Division" => Narrowed([(unsigned ? CilOpCodes.Div_Un : CilOpCodes.Div, null)], narrow),
            "op_Modulus" => Narrowed([(unsigned ? CilOpCodes.Rem_Un : CilOpCodes.Rem, null)], narrow),
            "op_UnaryNegation" => Narrowed([(CilOpCodes.Neg, null)], narrow),
            "op_UnaryPlus" => [(CilOpCodes.Nop, null)],
            "op_Increment" => Narrowed([.. One(element), (CilOpCodes.Add, null)], narrow),
            "op_Decrement" => Narrowed([.. One(element), (CilOpCodes.Sub, null)], narrow),
            "op_Equality" => [(CilOpCodes.Ceq, null)],
            "op_Inequality" => [(CilOpCodes.Ceq, null), (CilOpCodes.Ldc_I4_0, null), (CilOpCodes.Ceq, null)],
            "op_LessThan" => [(unsigned ? CilOpCodes.Clt_Un : CilOpCodes.Clt, null)],
            "op_GreaterThan" => [(unsigned ? CilOpCodes.Cgt_Un : CilOpCodes.Cgt, null)],
            // For floats `<=` negates `cgt.un` to give false when an operand is NaN.
            "op_LessThanOrEqual" =>
            [
                (unsigned || floating ? CilOpCodes.Cgt_Un : CilOpCodes.Cgt, null), (CilOpCodes.Ldc_I4_0, null),
                (CilOpCodes.Ceq, null)
            ],
            "op_GreaterThanOrEqual" =>
            [
                (unsigned || floating ? CilOpCodes.Clt_Un : CilOpCodes.Clt, null), (CilOpCodes.Ldc_I4_0, null),
                (CilOpCodes.Ceq, null)
            ],
            "op_BitwiseAnd" => Bitwise(CilOpCodes.And),
            "op_BitwiseOr" => Bitwise(CilOpCodes.Or),
            "op_ExclusiveOr" => Bitwise(CilOpCodes.Xor),
            "op_OnesComplement" => Bitwise(CilOpCodes.Not),
            "op_LeftShift" => Shift(element, CilOpCodes.Shl, narrow),
            "op_RightShift" => Shift(element, unsigned ? CilOpCodes.Shr_Un : CilOpCodes.Shr, narrow),
            "op_UnsignedRightShift" => unsigned || element is ElementType.I4 or ElementType.I8
                ? Shift(element, CilOpCodes.Shr_Un, narrow)
                : null,
            "get_Zero" or "get_AdditiveIdentity" => Constant(element, 0),
            "get_One" or "get_MultiplicativeIdentity" => One(element),
            "get_NegativeOne" => unsigned ? null : Constant(element, -1),
            _ when member.StartsWith("get_", StringComparison.Ordinal) => Field(element, type, member[4..]),
            _ => null
        };
    }

    private static (CilOpCode? Plain, CilOpCode? Checked) Narrowing(ElementType element)
    {
        return element switch
        {
            ElementType.I1 => (CilOpCodes.Conv_I1, CilOpCodes.Conv_Ovf_I1),
            ElementType.U1 => (CilOpCodes.Conv_U1, CilOpCodes.Conv_Ovf_U1),
            ElementType.I2 => (CilOpCodes.Conv_I2, CilOpCodes.Conv_Ovf_I2),
            ElementType.U2 or ElementType.Char => (CilOpCodes.Conv_U2, CilOpCodes.Conv_Ovf_U2),
            _ => (null, null)
        };
    }

    private static List<(CilOpCode, object?)> Narrowed(List<(CilOpCode, object?)> instructions, CilOpCode? narrow)
    {
        if (narrow is { } conversion) instructions.Add((conversion, null));

        return instructions;
    }

    // C# masks a shift count to the width of the shifted value.
    private static List<(CilOpCode, object?)>? Shift(ElementType element, CilOpCode shift, CilOpCode? narrow)
    {
        int? bits = element switch
        {
            ElementType.I1 or ElementType.U1 => 8,
            ElementType.I2 or ElementType.U2 or ElementType.Char => 16,
            ElementType.I4 or ElementType.U4 => 32,
            ElementType.I8 or ElementType.U8 => 64,
            _ => null
        };

        return bits is { } width
            ? Narrowed([(CilOpCodes.Ldc_I4, width - 1), (CilOpCodes.And, null), (shift, null)], narrow)
            : null;
    }

    private static List<(CilOpCode, object?)> One(ElementType element)
    {
        return Constant(element, 1);
    }

    private static List<(CilOpCode, object?)>? Field(ElementType element, Type type, string name)
    {
        if (element is ElementType.I or ElementType.U) return null;

        var field = type.GetField(name, BindingFlags.Public | BindingFlags.Static);

        return field is { IsLiteral: true } or { IsInitOnly: true } ? Constant(element, field.GetValue(null)!) : null;
    }

    private static List<(CilOpCode, object?)> Constant(ElementType element, object value)
    {
        return element switch
        {
            ElementType.R4 => [(CilOpCodes.Ldc_R4, Convert.ToSingle(value))],
            ElementType.R8 => [(CilOpCodes.Ldc_R8, Convert.ToDouble(value))],
            ElementType.I8 => [(CilOpCodes.Ldc_I8, Convert.ToInt64(value))],
            ElementType.U8 => [(CilOpCodes.Ldc_I8, unchecked((long)Convert.ToUInt64(Signless(value))))],
            ElementType.U4 => [(CilOpCodes.Ldc_I4, unchecked((int)Convert.ToUInt32(Signless(value))))],
            ElementType.I => [(CilOpCodes.Ldc_I4, Convert.ToInt32(value)), (CilOpCodes.Conv_I, null)],
            ElementType.U => [(CilOpCodes.Ldc_I4, Convert.ToInt32(value)), (CilOpCodes.Conv_U, null)],
            _ => [(CilOpCodes.Ldc_I4, Convert.ToInt32(value))]
        };
    }

    private static object Signless(object value)
    {
        return value is int small ? (ulong)small : value;
    }
}
