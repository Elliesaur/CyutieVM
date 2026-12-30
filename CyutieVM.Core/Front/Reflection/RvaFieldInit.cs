using AsmResolver;
using AsmResolver.DotNet;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Metadata;
using CyutieVM.Core.Front.Metadata.Extensions;
using CyutieVM.Core.Values;
using Echo.Ast;
using System.Buffers.Binary;

namespace CyutieVM.Core.Front.Reflection;

/// <summary>Recognizes and decodes csc's RVA-mapped array literals at compile time.</summary>
internal static class RvaFieldInit
{
    /// <summary>The most elements an array literal may have to be baked as element stores.</summary>
    public const int MaxBakedArrayElements = 256;

    /// <summary>The most elements an array literal may have to be baked as a cell run.</summary>
    public const int MaxArrayLiteralSize = 1 << 20;

    public static bool IsInitializeArray(IMethodDescriptor? callee)
    {
        // A user's own RuntimeHelpers must not be replaced by the bake. Framework callees are MemberReferences.
        return callee is MemberReference
               && callee.Name == "InitializeArray"
               && callee.DeclaringType?.IsTypeOf("System.Runtime.CompilerServices", "RuntimeHelpers") == true
               && callee.Signature is { } signature
               && signature.ParameterTypes.Count == 2;
    }

    /// <summary>
    ///     Matches <c>dup(newarr &lt;elem&gt;(&lt;len&gt;))</c> as the first half of the idiom in Echo's form.
    /// </summary>
    public static bool TryArrayLiteralDup(
        Expression<CilInstruction> expression,
        out InstructionExpression<CilInstruction>? newarr)
    {
        newarr = null;
        if (expression is not InstructionExpression<CilInstruction> { Instruction.OpCode.Code: CilCode.Dup } dup)
            return false;
        if (dup.Arguments is not
            [InstructionExpression<CilInstruction> { Instruction.OpCode.Code: CilCode.Newarr } newarrExpression])
            return false;

        newarr = newarrExpression;
        return true;
    }

    /// <summary>
    ///     Matches the <c>call</c> whose arguments are the <c>dup</c>'d array and an <c>ldtoken</c> of a field of this
    ///     module.
    /// </summary>
    public static bool TryInitializeArrayCall(
        InstructionExpression<CilInstruction> call,
        out Expression<CilInstruction>? arrayArgument,
        out FieldDefinition? rvaField)
    {
        arrayArgument = null;
        rvaField = null;
        if (call.Arguments.Count != 2)
            return false;
        if (call.Arguments[1] is not InstructionExpression<CilInstruction>
            {
                Instruction.OpCode.Code: CilCode.Ldtoken, Arguments.Count: 0
            } ldtoken)
            return false;
        if (ldtoken.Instruction.Operand is not FieldDefinition field)
            return false;

        arrayArgument = call.Arguments[0];
        rvaField = field;
        return true;
    }

    public static bool TryDecode(
        InstructionExpression<CilInstruction> newarr,
        FieldDefinition rvaField,
        out IReadOnlyList<Value> elements,
        out string refusal)
    {
        elements = [];
        if (!TryLength(newarr, out var length, out refusal)) return false;

        if (!TryDecodeElements(
                newarr.Instruction.Operand as ITypeDefOrRef, length, rvaField, MaxBakedArrayElements, out var cells,
                out var floating, out refusal))
            return false;

        var decoded = new Value[cells.Length];
        for (var i = 0; i < decoded.Length; i++)
            decoded[i] = floating ? Value.F64(BitConverter.Int64BitsToDouble(cells[i])) : Value.I64(cells[i]);

        elements = decoded;
        return true;
    }

    /// <summary>
    ///     Decodes a recognized literal of at most <see cref="MaxArrayLiteralSize" /> elements into cells.
    /// </summary>
    public static bool TryDecodeCells(
        InstructionExpression<CilInstruction> newarr,
        FieldDefinition rvaField,
        out IReadOnlyList<long> cells,
        out string refusal)
    {
        cells = [];
        if (!TryLength(newarr, out var length, out refusal)) return false;
        if (!TryDecodeElements(
                newarr.Instruction.Operand as ITypeDefOrRef, length, rvaField, MaxArrayLiteralSize, out var decoded,
                out _, out refusal))
            return false;

        cells = decoded;
        return true;
    }

    private static bool TryLength(
        InstructionExpression<CilInstruction> newarr, out int length, out string refusal)
    {
        length = 0;
        refusal = string.Empty;
        if (newarr.Arguments is [InstructionExpression<CilInstruction> lengthExpression]
            && TryConstantInt32(lengthExpression.Instruction, out length))
            return true;

        refusal = "an array literal whose newarr length is not a compile-time integer constant cannot be baked.";
        return false;
    }

    private static bool TryDecodeElements(
        ITypeDefOrRef? elementType,
        int length,
        FieldDefinition rvaField,
        int limit,
        out long[] cells,
        out bool floating,
        out string refusal)
    {
        cells = [];
        floating = false;

        if (BakeableScalar(elementType) is not { } element)
        {
            refusal =
                $"an array literal of element type {elementType?.FullName ?? "<none>"} cannot be decoded from its RVA blob (only fixed-width scalars are).";
            return false;
        }

        if (!rvaField.HasFieldRva || rvaField.FieldRva is not { } segment)
        {
            refusal = $"the array literal's initializer field {rvaField.FullName} has no field RVA data to bake.";
            return false;
        }

        var blob = segment.WriteIntoArray();

        // The blob of a UTF-8 literal is longer than the array by its terminator.
        if (length < 0 || (long)length * element.Bytes > blob.Length)
        {
            refusal =
                $"the array literal's {blob.Length}-byte RVA blob does not hold {length} elements of "
                + $"{element.Bytes} bytes.";
            return false;
        }

        if (length > limit)
        {
            refusal = $"an array literal of {length} elements exceeds the {limit}-element budget.";
            return false;
        }

        var decoded = new long[length];
        for (var i = 0; i < length; i++)
            decoded[i] = ReadElement(blob.AsSpan(i * element.Bytes, element.Bytes), element.IsSigned, element.IsFloat);

        cells = decoded;
        floating = element.IsFloat;
        refusal = string.Empty;
        return true;
    }

    private static CorLibScalar? BakeableScalar(ITypeDefOrRef? elementType)
    {
        if (elementType is null) return null;

        ITypeDescriptor stored = elementType.EnumUnderlyingType() ?? (ITypeDescriptor)elementType;

        return CorLibScalars.Of(stored) is { IsNative: false } scalar ? scalar : null;
    }

    private static long ReadElement(ReadOnlySpan<byte> bytes, bool signed, bool floating)
    {
        if (floating)
            return bytes.Length == 4
                ? BitConverter.DoubleToInt64Bits(BinaryPrimitives.ReadSingleLittleEndian(bytes))
                : BinaryPrimitives.ReadInt64LittleEndian(bytes);

        return bytes.Length switch
        {
            1 => signed ? (sbyte)bytes[0] : bytes[0],
            2 => signed
                ? BinaryPrimitives.ReadInt16LittleEndian(bytes)
                : BinaryPrimitives.ReadUInt16LittleEndian(bytes),
            // This VM's canonical Int32 cell is sign extended.
            4 => BinaryPrimitives.ReadInt32LittleEndian(bytes),
            _ => BinaryPrimitives.ReadInt64LittleEndian(bytes)
        };
    }

    internal static bool TryConstantInt32(CilInstruction instruction, out int value)
    {
        if (!instruction.IsLdcI4())
        {
            value = 0;
            return false;
        }

        value = instruction.GetLdcI4Constant();
        return true;
    }

    /// <summary>Enumerates the RVA fields <paramref name="method" />'s body has baked away.</summary>
    public static IEnumerable<FieldDefinition> BakedFields(MethodDefinition method)
    {
        if (method.CilMethodBody is not { } body)
            yield break;

        IList<CilInstruction> instructions = body.Instructions;
        for (var i = 0; i < instructions.Count; i++)
            if (IsBakeableArrayLiteralInit(instructions, i, out var field))
                yield return field!;
    }

    /// <summary>
    ///     Matches csc's array literal (<c>ldc.i4 N; newarr &lt;elem&gt;; dup; ldtoken &lt;field&gt;; call
    ///     InitializeArray</c>) with the <c>call</c> at <paramref name="index" />.
    /// </summary>
    public static bool IsArrayLiteralInitShape(
        IList<CilInstruction> instructions,
        int index,
        out FieldDefinition? rvaField,
        out ITypeDefOrRef? elementType,
        out int length)
    {
        rvaField = null;
        elementType = null;
        length = 0;

        if (index < 4 || index >= instructions.Count) return false;
        if (instructions[index].OpCode.Code != CilCode.Call) return false;
        if (instructions[index].Operand is not IMethodDescriptor callee || !IsInitializeArray(callee)) return false;
        if (instructions[index - 1].OpCode.Code != CilCode.Ldtoken) return false;
        if (instructions[index - 1].Operand is not FieldDefinition field) return false;
        if (instructions[index - 2].OpCode.Code != CilCode.Dup) return false;
        if (instructions[index - 3].OpCode.Code != CilCode.Newarr) return false;
        if (!TryConstantInt32(instructions[index - 4], out var constantLength)) return false;

        rvaField = field;
        elementType = instructions[index - 3].Operand as ITypeDefOrRef;
        length = constantLength;
        return true;
    }

    /// <summary>Matches an array literal that can be decoded and is within the baking budget.</summary>
    public static bool IsBakeableArrayLiteralInit(
        IList<CilInstruction> instructions, int index, out FieldDefinition? rvaField)
    {
        if (!IsDecodableArrayLiteralInit(instructions, index, out rvaField, out _))
        {
            rvaField = null;
            return false;
        }

        return true;
    }

    /// <summary>Matches a decodable array literal too long to bake.</summary>
    public static bool IsArrayLiteralInit(IList<CilInstruction> instructions, int index)
    {
        return IsDecodableArrayLiteralInit(instructions, index, out _, out var length)
               && length > MaxBakedArrayElements;
    }

    private static bool IsDecodableArrayLiteralInit(
        IList<CilInstruction> instructions, int index, out FieldDefinition? rvaField, out int length)
    {
        if (!IsArrayLiteralInitShape(instructions, index, out rvaField, out var elementType, out length))
            return false;

        return TryDecodeElements(elementType, length, rvaField!, MaxArrayLiteralSize, out _, out _, out _);
    }
}
