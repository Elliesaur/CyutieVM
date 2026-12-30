using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Collections;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;

namespace CyutieVM.Core.Generate.Emit.Analysis;

// The walk tracks entry types as well as depth. It rejects a 64-bit shift count and a 64-bit value stored into a
// narrower slot.
internal static partial class EmissionVerifier
{
    private enum StackKind
    {
        Unknown,
        Int32,
        Int64,
        NativeInt,
        Float,
        Reference,
        Pointer
    }

    private const int Headroom = 8;

    private static bool Widened(Span<StackKind> already, ReadOnlySpan<StackKind> reached)
    {
        var widened = false;
        for (var at = 0; at < already.Length; at++)
        {
            if (already[at] == reached[at] || already[at] is StackKind.Unknown) continue;

            already[at] = StackKind.Unknown;
            widened = true;
        }

        return widened;
    }

    private static int Taken(
        MethodDefinition method,
        CilInstruction instruction,
        CilMethodBody body,
        StackKind[] arena,
        int place,
        int held,
        StackKind[] stack)
    {
        // One buffer is reused for the whole walk. It holds the deepest stack plus the headroom one instruction pushes.
        Array.Copy(arena, place, stack, 0, held);
        var depth = held;
        var most = held + Headroom;

        StackKind Pop()
        {
            if (depth == 0) throw Malformed(method, instruction, "takes a value off an empty stack");

            return stack[--depth];
        }

        void Push(StackKind kind)
        {
            if (depth == most) throw Malformed(method, instruction, "pushes past the stack depth its body allows");

            stack[depth++] = kind;
        }

        if (instruction.IsStloc())
        {
            CheckStack(method, instruction, Local(instruction, body), Pop(), "a local");

            return depth;
        }

        if (instruction.IsStarg())
        {
            CheckStack(method, instruction, Argument(instruction, method), Pop(), "an argument");

            return depth;
        }

        switch (instruction.OpCode.Code)
        {
            case CilCode.Shl:
            case CilCode.Shr:
            case CilCode.Shr_Un:
                var distance = Pop();
                var shifted = Pop();
                if (distance is not (StackKind.Unknown or StackKind.Int32 or StackKind.NativeInt))
                    throw Malformed(
                        method, instruction,
                        $"shifts by a value of {Named(distance)} but the distance must be an int32 or a native int");

                if (shifted is StackKind.Float or StackKind.Reference)
                    throw Malformed(
                        method, instruction, $"shifts a value of {Named(shifted)} that has no places");

                Push(shifted);

                return depth;

            case CilCode.Add:
            case CilCode.Sub:
            case CilCode.Mul:
            case CilCode.Div:
            case CilCode.Div_Un:
            case CilCode.Rem:
            case CilCode.Rem_Un:
            case CilCode.And:
            case CilCode.Or:
            case CilCode.Xor:
            case CilCode.Add_Ovf:
            case CilCode.Add_Ovf_Un:
            case CilCode.Sub_Ovf:
            case CilCode.Sub_Ovf_Un:
            case CilCode.Mul_Ovf:
            case CilCode.Mul_Ovf_Un:
                var right = Pop();
                var left = Pop();
                Push(Computed(method, instruction, left, right));

                return depth;

            case CilCode.Neg:
            case CilCode.Not:
                Push(Pop());

                return depth;

            case CilCode.Ceq:
            case CilCode.Cgt:
            case CilCode.Cgt_Un:
            case CilCode.Clt:
            case CilCode.Clt_Un:
                var second = Pop();
                var first = Pop();
                Compared(method, instruction, first, second);
                Push(StackKind.Int32);

                return depth;

            case CilCode.Beq:
            case CilCode.Beq_S:
            case CilCode.Bne_Un:
            case CilCode.Bne_Un_S:
            case CilCode.Bge:
            case CilCode.Bge_S:
            case CilCode.Bge_Un:
            case CilCode.Bge_Un_S:
            case CilCode.Bgt:
            case CilCode.Bgt_S:
            case CilCode.Bgt_Un:
            case CilCode.Bgt_Un_S:
            case CilCode.Ble:
            case CilCode.Ble_S:
            case CilCode.Ble_Un:
            case CilCode.Ble_Un_S:
            case CilCode.Blt:
            case CilCode.Blt_S:
            case CilCode.Blt_Un:
            case CilCode.Blt_Un_S:
                var against = Pop();
                var tested = Pop();
                Compared(method, instruction, tested, against);

                return depth;

            case CilCode.Dup:
                var duplicated = Pop();
                Push(duplicated);
                Push(duplicated);

                return depth;

            case CilCode.Stfld:
                CheckStack(method, instruction, Field(instruction), Pop(), "a field");
                Pop();

                return depth;

            case CilCode.Stsfld:
                CheckStack(method, instruction, Field(instruction), Pop(), "a static field");

                return depth;

            case CilCode.Stobj:
                CheckStack(
                    method, instruction, ExpectedKind(method, instruction), Pop(),
                    "the storage a pointer names");
                Pop();

                return depth;

            case CilCode.Stind_I1:
            case CilCode.Stind_I2:
            case CilCode.Stind_I4:
            case CilCode.Stind_I8:
            case CilCode.Stind_I:
            case CilCode.Stind_R4:
            case CilCode.Stind_R8:
            case CilCode.Stind_Ref:
                CheckStack(
                    method, instruction, Through(instruction.OpCode.Code), Pop(),
                    "the storage a pointer names");
                Pop();

                return depth;

            case CilCode.Stelem:
            case CilCode.Stelem_I1:
            case CilCode.Stelem_I2:
            case CilCode.Stelem_I4:
            case CilCode.Stelem_I8:
            case CilCode.Stelem_I:
            case CilCode.Stelem_R4:
            case CilCode.Stelem_R8:
            case CilCode.Stelem_Ref:
                CheckStack(method, instruction, Element(method, instruction), Pop(), "an element");
                var position = Pop();
                if (position is not (StackKind.Unknown or StackKind.Int32 or StackKind.NativeInt))
                    throw Malformed(
                        method, instruction,
                        $"reaches an element by a value of {Named(position)} but a position must be an int32 or a "
                        + "native int");

                Pop();

                return depth;

            case CilCode.Throw:
                var raised = Pop();
                if (raised is StackKind.Int32 or StackKind.Int64 or StackKind.Float)
                    throw Malformed(
                        method, instruction,
                        $"raises a value of {Named(raised)} but a fault must be a reference");

                return depth;
        }

        return Generic(method, instruction, body, stack, depth, most);
    }

    private static int Generic(
        MethodDefinition method,
        CilInstruction instruction,
        CilMethodBody body,
        StackKind[] stack,
        int depth,
        int most)
    {
        var taken = Math.Max(0, instruction.GetStackPopCount(body));
        Span<StackKind> popped = taken <= 16 ? stackalloc StackKind[16] : new StackKind[taken];
        popped = popped[..taken];
        for (var at = taken - 1; at >= 0; at--)
        {
            if (depth == 0) throw Malformed(method, instruction, "takes a value off an empty stack");

            popped[at] = stack[--depth];
        }

        if (ArgumentKinds(instruction) is { } passed) VerifyArguments(method, instruction, passed, popped);

        for (var at = 0; at < instruction.GetStackPushCount(); at++)
        {
            if (depth == most) throw Malformed(method, instruction, "pushes past the stack depth its body allows");

            stack[depth++] = Pushed(instruction);
        }

        return depth;
    }

    private static StackKind Pushed(CilInstruction instruction)
    {
        if (instruction.IsLdcI4()) return StackKind.Int32;
        if (instruction.IsLdloc())
            return instruction.Operand is CilLocalVariable local ? Kind(local.VariableType) : StackKind.Unknown;

        if (instruction.IsLdarg())
            return instruction.Operand is Parameter parameter ? Kind(parameter.ParameterType) : StackKind.Unknown;

        switch (instruction.OpCode.Code)
        {
            case CilCode.Ldc_I8:
            case CilCode.Conv_I8:
            case CilCode.Conv_U8:
            case CilCode.Conv_Ovf_I8:
            case CilCode.Conv_Ovf_U8:
            case CilCode.Conv_Ovf_I8_Un:
            case CilCode.Conv_Ovf_U8_Un:
            case CilCode.Ldind_I8:
            case CilCode.Ldelem_I8:
                return StackKind.Int64;

            case CilCode.Conv_I4:
            case CilCode.Conv_U4:
            case CilCode.Conv_I1:
            case CilCode.Conv_U1:
            case CilCode.Conv_I2:
            case CilCode.Conv_U2:
            case CilCode.Conv_Ovf_I4:
            case CilCode.Conv_Ovf_U4:
            case CilCode.Conv_Ovf_I1:
            case CilCode.Conv_Ovf_U1:
            case CilCode.Conv_Ovf_I2:
            case CilCode.Conv_Ovf_U2:
            case CilCode.Conv_Ovf_I4_Un:
            case CilCode.Conv_Ovf_U4_Un:
            case CilCode.Conv_Ovf_I1_Un:
            case CilCode.Conv_Ovf_U1_Un:
            case CilCode.Conv_Ovf_I2_Un:
            case CilCode.Conv_Ovf_U2_Un:
            case CilCode.Ldind_I1:
            case CilCode.Ldind_U1:
            case CilCode.Ldind_I2:
            case CilCode.Ldind_U2:
            case CilCode.Ldind_I4:
            case CilCode.Ldind_U4:
            case CilCode.Ldelem_I1:
            case CilCode.Ldelem_U1:
            case CilCode.Ldelem_I2:
            case CilCode.Ldelem_U2:
            case CilCode.Ldelem_I4:
            case CilCode.Ldelem_U4:
                return StackKind.Int32;

            case CilCode.Conv_R4:
            case CilCode.Conv_R8:
            case CilCode.Conv_R_Un:
            case CilCode.Ldc_R4:
            case CilCode.Ldc_R8:
            case CilCode.Ldind_R4:
            case CilCode.Ldind_R8:
            case CilCode.Ldelem_R4:
            case CilCode.Ldelem_R8:
                return StackKind.Float;

            case CilCode.Conv_I:
            case CilCode.Conv_U:
            case CilCode.Conv_Ovf_I:
            case CilCode.Conv_Ovf_U:
            case CilCode.Conv_Ovf_I_Un:
            case CilCode.Conv_Ovf_U_Un:
            case CilCode.Ldlen:
            case CilCode.Ldftn:
            case CilCode.Ldvirtftn:
                return StackKind.NativeInt;

            case CilCode.Ldnull:
            case CilCode.Ldstr:
            case CilCode.Newarr:
            case CilCode.Newobj:
            case CilCode.Box:
            case CilCode.Castclass:
            case CilCode.Isinst:
            case CilCode.Ldind_Ref:
            case CilCode.Ldelem_Ref:
                return StackKind.Reference;

            case CilCode.Ldloca:
            case CilCode.Ldloca_S:
            case CilCode.Ldarga:
            case CilCode.Ldarga_S:
            case CilCode.Ldflda:
            case CilCode.Ldsflda:
            case CilCode.Ldelema:
            case CilCode.Unbox:
                return StackKind.Pointer;

            case CilCode.Ldfld:
            case CilCode.Ldsfld:
                return instruction.Operand is IFieldDescriptor { Signature: { } field }
                    ? Kind(field.FieldType)
                    : StackKind.Unknown;

            case CilCode.Call:
            case CilCode.Callvirt:
            case CilCode.Calli:
                return instruction.Operand is IMethodDescriptor { Signature: { } called }
                    ? Kind(called.ReturnType)
                    : StackKind.Unknown;
        }

        return StackKind.Unknown;
    }

    private static IReadOnlyList<StackKind>? ArgumentKinds(CilInstruction instruction)
    {
        if (instruction.OpCode.Code is not (CilCode.Call or CilCode.Callvirt or CilCode.Newobj)) return null;

        return instruction.Operand is IMethodDescriptor { Signature: { } signature }
            ? [.. signature.ParameterTypes.Select(Kind)]
            : null;
    }

    private static void VerifyArguments(
        MethodDefinition method,
        CilInstruction instruction,
        IReadOnlyList<StackKind> states,
        ReadOnlySpan<StackKind> popped)
    {
        var from = popped.Length - states.Count;
        if (from < 0) return;

        for (var at = 0; at < states.Count; at++)
        {
            if (Compatible(states[at], popped[from + at])) continue;

            throw Malformed(
                method, instruction,
                $"passes {Named(popped[from + at])} at position {at} but the call takes "
                + Named(states[at]));
        }
    }

    private static void CheckReturn(MethodDefinition method, CilInstruction instruction, StackKind held)
    {
        var returned = method.Signature?.ReturnType;
        if (returned is null || Compatible(Kind(returned), held)) return;

        throw Malformed(
            method, instruction,
            $"returns {Named(held)} where the method returns {Named(Kind(returned))}");
    }

    private static StackKind Computed(
        MethodDefinition method, CilInstruction instruction, StackKind left, StackKind right)
    {
        if (left is StackKind.Pointer || right is StackKind.Pointer) return StackKind.Pointer;

        if (!Compatible(left, right))
            throw Malformed(
                method, instruction,
                $"computes over {Named(left)} and {Named(right)} that are not one shape");

        return left is StackKind.Unknown ? right : left;
    }

    private static void Compared(
        MethodDefinition method, CilInstruction instruction, StackKind left, StackKind right)
    {
        if (Compatible(left, right)) return;

        throw Malformed(
            method, instruction,
            $"compares {Named(left)} against {Named(right)} that are not one shape");
    }

    private static void CheckStack(
        MethodDefinition method, CilInstruction instruction, StackKind holds, StackKind value, string what)
    {
        if (Compatible(holds, value)) return;

        throw Malformed(
            method, instruction,
            $"stores {Named(value)} in {what} containing {Named(holds)}");
    }

    private static StackKind Field(CilInstruction instruction)
    {
        return instruction.Operand is IFieldDescriptor { Signature: { } field }
            ? Kind(field.FieldType)
            : StackKind.Unknown;
    }

    private static StackKind ExpectedKind(MethodDefinition method, CilInstruction instruction)
    {
        if (instruction.Operand is not ITypeDefOrRef named) return StackKind.Unknown;

        return method.DeclaringType?.DeclaringModule?.CorLibTypeFactory.FromType(named) is { } primitive
            ? Kind(primitive)
            : StackKind.Unknown;
    }

    private static StackKind Through(CilCode code)
    {
        return code switch
        {
            CilCode.Stind_I1 or CilCode.Stind_I2 or CilCode.Stind_I4 => StackKind.Int32,
            CilCode.Stind_I8 => StackKind.Int64,
            CilCode.Stind_I => StackKind.NativeInt,
            CilCode.Stind_R4 or CilCode.Stind_R8 => StackKind.Float,
            CilCode.Stind_Ref => StackKind.Reference,
            _ => StackKind.Unknown
        };
    }

    private static StackKind Element(MethodDefinition method, CilInstruction instruction)
    {
        return instruction.OpCode.Code switch
        {
            CilCode.Stelem_I1 or CilCode.Stelem_I2 or CilCode.Stelem_I4 => StackKind.Int32,
            CilCode.Stelem_I8 => StackKind.Int64,
            CilCode.Stelem_I => StackKind.NativeInt,
            CilCode.Stelem_R4 or CilCode.Stelem_R8 => StackKind.Float,
            CilCode.Stelem_Ref => StackKind.Reference,
            _ => ExpectedKind(method, instruction)
        };
    }

    private static StackKind Local(CilInstruction instruction, CilMethodBody body)
    {
        return Kind(instruction.GetLocalVariable(body.LocalVariables).VariableType);
    }

    private static StackKind Argument(CilInstruction instruction, MethodDefinition method)
    {
        return Kind(instruction.GetParameter(method.Parameters).ParameterType);
    }

    private static bool Compatible(StackKind holds, StackKind value)
    {
        if (holds == value || holds is StackKind.Unknown || value is StackKind.Unknown) return true;

        return (holds, value) switch
        {
            (StackKind.Int32, StackKind.NativeInt) => true,
            (StackKind.NativeInt, StackKind.Int32) => true,
            (StackKind.NativeInt, StackKind.Pointer) => true,
            (StackKind.Pointer, StackKind.NativeInt) => true,
            (StackKind.Pointer, StackKind.Reference) => true,
            (StackKind.Reference, StackKind.Pointer) => true,
            _ => false
        };
    }

    private static StackKind Kind(TypeSignature type)
    {
        return type.ElementType switch
        {
            ElementType.Boolean or ElementType.Char or ElementType.I1 or ElementType.U1
                or ElementType.I2 or ElementType.U2 or ElementType.I4 or ElementType.U4 => StackKind.Int32,
            ElementType.I8 or ElementType.U8 => StackKind.Int64,
            ElementType.I or ElementType.U or ElementType.FnPtr => StackKind.NativeInt,
            ElementType.R4 or ElementType.R8 => StackKind.Float,
            ElementType.String or ElementType.Object or ElementType.Class or ElementType.SzArray
                or ElementType.Array => StackKind.Reference,
            ElementType.Ptr or ElementType.ByRef => StackKind.Pointer,
            _ => StackKind.Unknown
        };
    }

    private static string Named(StackKind kind)
    {
        return kind switch
        {
            StackKind.Int32 => "an int32",
            StackKind.Int64 => "an int64",
            StackKind.NativeInt => "a native int",
            StackKind.Float => "a floating value",
            StackKind.Reference => "a reference",
            StackKind.Pointer => "a pointer",
            _ => "a value of unknown shape"
        };
    }
}
