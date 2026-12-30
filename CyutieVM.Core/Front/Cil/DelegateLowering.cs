using AsmResolver.DotNet;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Compile.Calls;
using CyutieVM.Core.EGraph;
using CyutieVM.Core.Front.Metadata;
using CyutieVM.Core.Front.Structs;
using CyutieVM.Core.Select.Lowering;
using CyutieVM.Core.Values;

namespace CyutieVM.Core.Front.Cil;

/// <summary>Lowers equality, hash and target queries on delegates the program created.</summary>
internal static class DelegateLowering
{
    private const int HashFactor = 31;

    /// <summary>Lowers a delegate equality or hash call. Returns <c>null</c> for any other call.</summary>
    internal static EClassId? TryLower(
        IMethodDescriptor? callee, EClassId[] args, LiftCore core, ConventionPlan? conventions, CilInstruction? instruction,
        IReadOnlyDictionary<EClassId, int>? provenTypes = null, IReadOnlySet<EClassId>? notDelegates = null)
    {
        if (callee?.Signature is not { } signature || callee.Name?.ToString() is not { } name) return null;
        if (callee.DeclaringType?.IsTypeOf("System", "Object") == true && provenTypes is not null)
        {
            RefuseUnprovenReceiver(callee, name, args, core, conventions, provenTypes, notDelegates, instruction);

            return null;
        }

        if (!FrameworkTypes.IsDelegateBase(callee.DeclaringType)) return null;

        if (name == "get_Target" && signature.HasThis && args.Length == 1)
        {
            if (IsHostObject(core, args[0])) return null;
            if (conventions is not { ConstructedDelegates.Count: > 0, ReceivesHostDelegates: false }) return null;

            return core.EmitLoadField(core.NullChecked(args[0]), DelegateShape.TargetCell);
        }

        if (name is "Combine" or "Remove" or "RemoveAll" or "CombineImpl" or "RemoveImpl" or "GetInvocationList")
        {
            RefuseMulticast(core, args, conventions, instruction, name);

            return null;
        }

        var equality = name is "op_Equality" or "op_Inequality" && !signature.HasThis && args.Length == 2;
        var hash = name == "GetHashCode" && signature.HasThis && args.Length == 1;
        var equals = name == "Equals" && signature.HasThis && args.Length == 2;
        if (!equality && !hash && !equals) return null;

        if (equals)
        {
            if (IsHostObject(core, args[0])) return null;

            throw new UnsupportedIlException(instruction,
                "The compiler cannot tell whether the object passed to Delegate.Equals is a delegate it made. Compare "
                + "the delegates with == instead.");
        }

        if (conventions is { SharesDelegateCode: true })
            throw new UnsupportedIlException(instruction,
                "A program that wraps one method in two delegate types cannot compare or hash a delegate because "
                + "delegates are compared by their code and target.");

        if (equality)
        {
            var leftMissing = IsNull(core, args[0]);
            var rightMissing = IsNull(core, args[1]);
            if (!leftMissing && !rightMissing && (IsHostObject(core, args[0]) || IsHostObject(core, args[1])))
                return null;

            if (!leftMissing && !rightMissing) RefuseHostPossible(core, args, conventions, instruction);

            var equal = leftMissing || rightMissing
                ? Missing(core, args, leftMissing)
                : Equal(core, args[0], args[1]);

            return name == "op_Equality"
                ? equal
                : core.EmitBinary(ENodeOp.Xor, equal, core.EmitConst(Value.I64(1)));
        }

        if (IsHostObject(core, args[0])) return null;

        RefuseHostPossible(core, [args[0]], conventions, instruction);

        return Hash(core, args[0]);
    }

    // A host delegate has no readable cells. An operand not proven to be the program's own is refused when the program
    // receives delegates from the framework.
    private static void RefuseHostPossible(
        LiftCore core, EClassId[] operands, ConventionPlan? conventions, CilInstruction? instruction)
    {
        if (conventions is not { ReceivesHostDelegates: true }) return;
        if (operands.All(operand => core.ReferenceKinds.Of(operand) == ReferenceKind.Pointer)) return;

        throw new UnsupportedIlException(instruction,
            "The program takes delegates from the framework and this compile cannot prove it made the delegate "
            + "compared or hashed here. A delegate from the host is not two cells and reading it as one would give a "
            + "wrong result.");
    }

    // A delegate made here has one target and one code. Lists of several delegates, removal and listing are not
    // supported. A call whose operands all belong to the host is left to the host.
    private static void RefuseMulticast(
        LiftCore core, EClassId[] args, ConventionPlan? conventions, CilInstruction? instruction, string name)
    {
        if (conventions is { ConstructedDelegates.Count: 0 }) return;
        if (args.All(argument => IsHostObject(core, argument))) return;

        throw new UnsupportedIlException(instruction,
            $"Delegate.{name} cannot be built here. Combining and removing need a cast to a delegate type of the "
            + "program after the call or a program with only one delegate type. That type's call must also return "
            + "nothing or a single value.");
    }

    private static void RefuseUnprovenReceiver(
        IMethodDescriptor callee, string name, EClassId[] args, LiftCore core, ConventionPlan? conventions,
        IReadOnlyDictionary<EClassId, int> provenTypes, IReadOnlySet<EClassId>? notDelegates,
        CilInstruction? instruction)
    {
        if (callee.Signature is not { HasThis: true }) return;
        if (!(name == "GetHashCode" && args.Length == 1) && !(name == "Equals" && args.Length == 2)) return;
        if (conventions is null || conventions.ConstructedDelegates.Count == 0) return;
        if (core.ReferenceKinds.Of(args[0]) is ReferenceKind.Handle or ReferenceKind.Pointer) return;
        if (provenTypes.ContainsKey(args[0]) || notDelegates?.Contains(args[0]) == true) return;

        throw new UnsupportedIlException(instruction,
            $"Object.{name} cannot be called on a receiver that may be a delegate this program makes. Compare "
            + "delegates with == and hash them through a collection.");
    }

    internal static bool IsNull(LiftCore core, EClassId value)
    {
        var found = core.Graph.Find(value);

        return found == core.Graph.Find(core.EmitConst(Value.Ref(core.Boundary.NullHandle)))
               || found == core.Graph.Find(core.EmitConst(Value.I64(0)));
    }

    // A missing delegate equals only another missing one.
    private static EClassId Missing(LiftCore core, EClassId[] args, bool leftMissing)
    {
        var other = leftMissing ? args[1] : args[0];
        if (IsNull(core, other)) return core.EmitConst(Value.I64(1));

        return core.EmitBinary(ENodeOp.Xor, core.EmitIsNonZero(other), core.EmitConst(Value.I64(1)));
    }

    private static bool IsHostObject(LiftCore core, EClassId delegateValue)
    {
        return core.ReferenceKinds.Of(delegateValue) == ReferenceKind.Handle;
    }

    // Both delegates are read even when missing. A read of a missing one lands in the low cells and is masked out
    // below. All steps are arithmetic to leave no compare as flags.
    private static EClassId Equal(LiftCore core, EClassId left, EClassId right)
    {
        var leftMade = core.EmitIsNonZero(left);
        var rightMade = core.EmitIsNonZero(right);
        var bothMade = core.EmitBinary(ENodeOp.And, leftMade, rightMade);

        var cells = core.EmitBinary(
            ENodeOp.Or,
            Differs(core, left, right, DelegateShape.TargetCell),
            Differs(core, left, right, DelegateShape.AddressCell));
        var cellsDiffer = core.EmitBinary(ENodeOp.And, cells, bothMade);
        var differs = core.EmitBinary(ENodeOp.Or, cellsDiffer, core.EmitBinary(ENodeOp.Xor, leftMade, rightMade));

        return core.EmitBinary(ENodeOp.Xor, differs, core.EmitConst(Value.I64(1)));
    }

    private static EClassId Differs(LiftCore core, EClassId left, EClassId right, int cell)
    {
        return core.EmitIsNonZero(
            core.EmitBinary(ENodeOp.Sub, core.EmitLoadField(left, cell), core.EmitLoadField(right, cell)));
    }

    private static EClassId Hash(LiftCore core, EClassId delegateValue)
    {
        var pair = core.NullChecked(delegateValue);
        var target = core.EmitLoadField(pair, DelegateShape.TargetCell);
        var code = core.EmitLoadField(pair, DelegateShape.AddressCell);
        var mixed = core.EmitBinary(
            ENodeOp.Add,
            core.EmitBinary(ENodeOp.Mul, target, core.EmitConst(Value.I64(HashFactor))),
            code);

        return core.EmitTruncate(mixed, 32, true);
    }
}
