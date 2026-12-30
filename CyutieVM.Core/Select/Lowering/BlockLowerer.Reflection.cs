using AsmResolver.DotNet;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.EGraph;
using CyutieVM.Core.Front.Analysis;
using CyutieVM.Core.Front.Cil.Patterns;
using CyutieVM.Core.Front.Reflection;
using CyutieVM.Core.Values;
using Echo.Ast;

namespace CyutieVM.Core.Select.Lowering;

// The idioms csc emits around ldtoken are folded at the call that consumes the token because ldtoken alone lowers to
// nothing here.
internal sealed partial class BlockLowerer
{
    private bool TryLowerReflectionIdiom(InstructionExpression<CilInstruction> e, CilInstruction ins,
        out (EClassId Id, Width Width)? result)
    {
        if (TryLowerArrayLiteral(e, ins, out result))
            return true;

        if (AstInterceptions.TryLowerTypeOf(_scope, e, ins, out result))
            return true;

        if (TryLowerTypeEquality(e, ins, out result))
            return true;

        if (TryLowerGetType(e, ins, out result))
            return true;

        if (TryLowerIdentityHash(e, ins, out result))
            return true;

        result = null;
        return false;
    }

    // The identity hash of an engine object is computed from its reference where only such objects reach the call. Host
    // objects and strings keep the host's hash.
    private bool TryLowerIdentityHash(InstructionExpression<CilInstruction> e, CilInstruction ins,
        out (EClassId Id, Width Width)? result)
    {
        result = null;
        if (ins.OpCode.Code != CilCode.Call
            || ins.Operand is not IMethodDescriptor { Name.Value: "GetHashCode" } hashed
            || hashed.DeclaringType?.IsTypeOf("System.Runtime.CompilerServices", "RuntimeHelpers") != true
            || e.Arguments is not [var argument]
            || ReachOf(ins, 0) is not { Kinds: var kinds }
            || (kinds & (ObjectKinds.Host | ObjectKinds.String)) != ObjectKinds.None)
            return false;

        result = (_core.EmitIdentityHash(Eval(argument).Id), Width.Int32);
        return true;
    }

    // GetType on a program object yields its class id as typeof does. Only equality against program classes is
    // supported.
    private bool TryLowerGetType(InstructionExpression<CilInstruction> e, CilInstruction ins,
        out (EClassId Id, Width Width)? result)
    {
        result = null;
        if (ins.OpCode.Code is not (CilCode.Call or CilCode.Callvirt)
            || ins.Operand is not IMethodDescriptor asking
            || !ReflectionSiteLowering.IsObjectGetType(asking)
            || e.Arguments is not [var receiver]
            || ReachOf(ins, 0) is not { Kinds: var kinds } reached
            || !kinds.HasFlag(ObjectKinds.Own))
            return false;

        var hosted = (kinds & (ObjectKinds.Host | ObjectKinds.String)) != ObjectKinds.None;
        var engine = kinds & ~(ObjectKinds.Host | ObjectKinds.String);
        if (engine != ObjectKinds.Own || reached.Classes.Any || !IsReadByTypeEqualitiesOnly(ins))
            throw Unsupported(ins,
                "GetType is called on a value that may be an object this program makes and such an object carries no "
                + "Type the host could read. The build supports it only where the class of every object that may reach "
                + "it is known and type equalities against the program's own classes read the result.");

        var reference = _core.NullChecked(Eval(receiver).Id);
        if (!hosted)
        {
            result = (ClassIdOf(ins, reached.Classes.Made, reference), Width.Int64);
            return true;
        }

        var none = (ComparedClasses(ins) is { } compared ? TagNoneOf(compared) : null)
                   ?? throw Unsupported(ins,
                       "GetType is called on a value that may be a host object or an object of this program. An "
                       + "equality reading the result compares it with something other than this program's classes.");

        var isHost = _core.EmitIsHostObject(reference);
        var instance = _core.EmitPick(isHost, _core.EmitConst(Value.Ref(_core.Boundary.NullHandle)), reference);
        result = (_core.EmitPick(isHost, none, ClassIdOf(ins, reached.Classes.Made, instance)), Width.Int64);
        return true;
    }

    private bool IsReadByTypeEqualitiesOnly(CilInstruction getType)
    {
        return _method?.CilMethodBody is { } body
               && LiftedBody.Of(body).Stack.Consumers(getType) is { Count: > 0 } uses
               && uses.All(use => use.Instruction.Operand is IMethodDescriptor compared
                                  && ReflectionSiteLowering.TryTypeEqualityKind(compared, out _));
    }

    // The classes each equality may compare this GetType with. Null if some use is not such an equality.
    private HashSet<TypeDefinition>? ComparedClasses(CilInstruction getType)
    {
        if (_method?.CilMethodBody is not { } body) return null;

        var view = LiftedBody.Of(body);
        if (view.Stack.Consumers(getType) is not { Count: > 0 } uses) return null;

        HashSet<TypeDefinition> classes = new(ReferenceEqualityComparer.Instance);
        foreach (var use in uses)
        {
            if (use.Instruction.Operand is not IMethodDescriptor compared
                || !ReflectionSiteLowering.TryTypeEqualityKind(compared, out _))
                return null;

            var other = 1 - use.Depth;
            if (ReflectionSiteLowering.OwnTypeof(view, use.Instruction, other) is { Type: var named })
            {
                classes.Add(named);
                continue;
            }

            if (view.Stack.Sources(use.Instruction, other) is not { } sources) return null;

            foreach (var source in sources)
            {
                if (source.Operand is not IMethodDescriptor otherAsking
                    || !ReflectionSiteLowering.IsObjectGetType(otherAsking)
                    || ReachOf(source, 0) is not { } otherReached
                    || (otherReached.Kinds & ~ObjectKinds.Own) != ObjectKinds.None
                    || otherReached.Classes.Any)
                    return null;

                classes.UnionWith(otherReached.Classes.Made);
            }
        }

        return classes;
    }

    // A tag that no class takes makes a host object compare unequal to all of them.
    private EClassId? TagNoneOf(IReadOnlyCollection<TypeDefinition> classes)
    {
        HashSet<long> taken = [];
        foreach (var made in classes)
        {
            if (ReflectionSiteLowering.TypeofTypeId(made, _objectShapes) is not { } id) return null;

            taken.Add(_core.Geometry.TagFor(id));
        }

        var free = 0L;
        while (taken.Contains(free)) free++;

        return _core.EmitConst(Value.I64(free));
    }

    private EClassId ClassIdOf(
        CilInstruction getType, IReadOnlyCollection<TypeDefinition> classes, EClassId reference)
    {
        if (classes.Count == 1 && ReflectionSiteLowering.TypeofTypeId(classes.First(), _objectShapes) is { } id)
            return _core.EmitTypeof(id);

        return classes.All(made => _objectShapes.TryGetValue(made, out var shape) && shape.Layout.IsPolymorphic)
            ? _core.EmitLoadInd(reference, _core.Geometry.TagOffset)
            : throw Unsupported(getType,
                "GetType is called on objects of several classes of this program and not all of them carry a key that "
                + "tells their class.");
    }

    private Reached? ReachOf(CilInstruction consumer, int depth)
    {
        return _method?.CilMethodBody is { } body && _compile.Reach is { } reach
            ? reach.Value.ReachOf(body, consumer, depth)
            : null;
    }

    private bool TryLowerArrayLiteral(InstructionExpression<CilInstruction> e, CilInstruction ins,
        out (EClassId Id, Width Width)? result)
    {
        // Matched at the call and before the argument loop because ldtoken has no opcode case here.
        if (ins.OpCode.Code == CilCode.Call
            && ins.Operand is IMethodDescriptor initArrayCallee
            && RvaFieldInit.IsInitializeArray(initArrayCallee))
        {
            if (!RvaFieldInit.TryInitializeArrayCall(e, out var literalArrayArgument, out var literalField))
                throw Unsupported(ins,
                    "An InitializeArray call outside the `newarr; dup; ldtoken <RVA field>` array-literal idiom is "
                    + "not supported.");
            if (literalArrayArgument is not VariableExpression<CilInstruction> literalVariable
                || !_arrayLiterals.TryGetValue(literalVariable.Variable, out var literal))
                throw Unsupported(ins,
                    "An InitializeArray call whose array is not the `dup`'d result of its own newarr is not "
                    + "supported.");
            // A literal of a packed element is written eight elements to a cell to match its array.
            var packed = _core.IsPacked(literal.Newarr.Instruction.Operand as ITypeDefOrRef);
            if (!RvaFieldInit.TryDecode(literal.Newarr, literalField!, out var literalElements, out var literalRefusal))
            {
                if (!_core.CanWriteLiteralRuns
                    || !RvaFieldInit.TryDecodeCells(literal.Newarr, literalField!, out var literalCells, out _))
                    throw Unsupported(ins, literalRefusal);

                _core.EmitRun(_core.Decode(literal.Array), packed ? LiftCore.PackedCells(literalCells) : literalCells);
                result = null;
                return true;
            }

            var literalTarget = _core.Decode(literal.Array);
            var literalClasses = new EClassId[literalElements.Count];
            for (var i = 0; i < literalElements.Count; i++) literalClasses[i] = _core.EmitConst(literalElements[i]);

            IReadOnlyList<EClassId> stored = packed
                ? [.. LiftCore.PackedCells([.. literalElements.Select(element => element.AsI64())]).Select(cell =>
                    _core.EmitConst(Value.I64(cell)))]
                : literalClasses;
            for (var i = 0; i < stored.Count; i++)
                _core.EmitStoreInd(literalTarget, stored[i], _core.Geometry.ArrayElementBase + i);

            RecordHostArrayLiteral(literalVariable.Variable, literal.Array, literalClasses);
            result = null;
            return true;
        }

        result = null;
        return false;
    }

    private bool TryLowerTypeEquality(InstructionExpression<CilInstruction> e, CilInstruction ins,
        out (EClassId Id, Width Width)? result)
    {
        if (ins.OpCode.Code == CilCode.Call
            && ins.Operand is IMethodDescriptor typeEqCallee
            && ReflectionSiteLowering.TryTypeEqualityKind(typeEqCallee, out var typeEqNegate))
        {
            var (typeEqLeft, _) = Eval(e.Arguments[0]);
            var (typeEqRight, _) = Eval(e.Arguments[1]);
            var typeEqCmp = _core.EmitCompare(
                CmpKind.Equal, false, _core.Decode(typeEqLeft), _core.Decode(typeEqRight));
            var typeEqResult = typeEqNegate
                ? _core.EmitCompare(CmpKind.Equal, false, _core.Decode(typeEqCmp), _core.EmitConst(Value.I64(0)))
                : typeEqCmp;
            result = (typeEqResult, Width.Int32);
            return true;
        }

        result = null;
        return false;
    }
}
