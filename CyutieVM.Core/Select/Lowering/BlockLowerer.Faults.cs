using AsmResolver.DotNet;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.EGraph;
using CyutieVM.Core.Front.Structs;
using CyutieVM.Core.Values;

namespace CyutieVM.Core.Select.Lowering;

// Reads the message and inner fault of an exception the module declares without calling the host.
internal sealed partial class BlockLowerer
{
    private EClassId? TryLowerFaultMember(CilInstruction ins, IMethodDescriptor callee, EClassId[] args)
    {
        if (!_core.Accepts.AddressCheckRaises || args.Length != 1) return null;
        if (callee.DeclaringType?.IsTypeOf("System", "Exception") != true) return null;

        var getter = callee.Name?.ToString();
        var message = getter == "get_Message";
        if (!message && getter != "get_InnerException") return null;
        if (_core.ReferenceKinds.Of(args[0]) == ReferenceKind.Handle) return null;
        if (_core.Module is not { } module) return null;

        var groups = FaultsByCell(message ? FrameworkBaseState.MessageCell : FrameworkBaseState.InnerCell,
            getter!, ins);
        if (groups.Count == 0) return null;

        var own = _core.EmitOwnObject(args[0]);
        var none = _core.EmitConst(Value.I64(0));
        var blank = _metadata.LowerDefaultBox(module.DefaultImporter.ImportTypeSignature(typeof(Exception)));
        var safe = _core.EmitPick(own, args[0], none);
        EClassId[] passed = [_core.EmitPick(own, blank, args[0])];
        _core.ReferenceKinds.Record(passed[0], ReferenceKind.Handle);

        var external = ResolveExternalCall(callee, ins,
            Held(_core.HostOperandsOf(callee, passed, _concreteType), callee, ins));
        var result = _core.EmitExternalCall(external, passed);

        foreach (var (offset, types) in groups)
        {
            var cell = _core.EmitLoadInd(safe, offset);
            var read = message ? WithDefaultMessage(safe, cell, types) : cell;
            result = _core.EmitPick(_core.EmitKeyedAs([.. types.Select(type => _objectShapes[type].TypeId)], safe),
                read, result);
        }

        if (message) _core.ReferenceKinds.Record(result, ReferenceKind.Handle);

        return result;
    }

    private EClassId WithDefaultMessage(EClassId receiver, EClassId cell, IReadOnlyList<TypeDefinition> types)
    {
        EClassId? text = null;
        foreach (var type in types)
        {
            var typed = _core.EmitLoadString(DefaultMessageOf(type));
            text = text is { } later
                ? _core.EmitPick(_core.EmitKeyedAs([_objectShapes[type].TypeId], receiver), typed, later)
                : typed;
        }

        return _core.EmitPick(_core.EmitIsNonZero(cell), cell, text!.Value);
    }

    private static string DefaultMessageOf(TypeDefinition type)
    {
        return $"Exception of type '{type.FullName.Replace('/', '+')}' was thrown.";
    }

    private SortedDictionary<int, List<TypeDefinition>> FaultsByCell(string cell, string getter, CilInstruction ins)
    {
        SortedDictionary<int, List<TypeDefinition>> groups = [];
        foreach (var type in _objectShapes.Keys)
        {
            var root = type;
            while (root.BaseType is TypeDefinition above) root = above;
            if (!FrameworkBaseState.IsMessageBase(root.BaseType)) continue;
            if (!_objectShapes.TryGetValue(root, out var rootShape)) continue;

            if (type.Methods.Any(method => method.IsVirtual && method.Name?.ToString() == getter))
                throw Unsupported(ins,
                    $"'{type.FullName}' overrides {getter}. A read of that member of an exception the module declares "
                    + "would read the cell and skip the override.");

            var offset = rootShape.Layout.FieldOffset(cell);
            if (!groups.TryGetValue(offset, out var types)) groups[offset] = types = [];
            types.Add(type);
        }

        return groups;
    }
}
