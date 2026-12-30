using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Collections;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Front.Cil.Patterns;
using CyutieVM.Core.Front.Metadata;
using CyutieVM.Core.Front.Metadata.Extensions;
using CyutieVM.Core.Front.Reflection;
using CyutieVM.Core.Front.Structs;

namespace CyutieVM.Core.Front.Analysis;

/// <summary>
///     Finds the kinds of object that may reach each value in a module. An untracked value gets every kind its type
///     allows. The host may return the module's delegates.
/// </summary>
internal sealed class ObjectReach
{
    private readonly ModuleDefinition _module;
    private readonly ObjectBounds _bounds;
    private readonly OwnDispatch _dispatch;

    // One node per instruction value, local, parameter, field and return.
    private readonly Dictionary<object, int> _nodes = new(ReferenceEqualityComparer.Instance);
    private readonly List<ObjectKinds> _bound = [];
    private readonly List<ObjectKinds> _held = [];
    private readonly List<List<int>> _flows = [];
    private readonly List<Allocations<TypeSignature>?> _arrays = [];
    private readonly List<Allocations<TypeDefinition>?> _classes = [];
    private readonly List<Allocations<TypeDefinition>?> _boxes = [];

    // Set only where the declared type is a module class or an interface that only module classes implement.
    private readonly List<TypeDefinition?> _declared = [];
    private readonly Dictionary<TypeDefinition, IReadOnlyList<TypeDefinition>> _concrete =
        new(ReferenceEqualityComparer.Instance);

    // Everything the module passes to the host that the host may return. The host receives a copy of an array and only
    // the elements escape.
    private readonly int _escaped;

    // Covers every store into an array of references by the module or by the host.
    private readonly int _elements;

    private ObjectReach(ModuleDefinition module)
    {
        _module = module;
        _bounds = new ObjectBounds(module);
        _dispatch = new OwnDispatch(module);
        _escaped = Node(new object(), ObjectKinds.All & ~ObjectKinds.EngineArray);
        _elements = Node(new object(), ObjectKinds.All);
        Reached(_elements);
        Flow(_elements, _escaped);
    }

    public static ObjectReach Of(ModuleDefinition module)
    {
        var reach = new ObjectReach(module);
        reach.Read();
        reach.Solve();
        return reach;
    }

    /// <summary>
    ///     Returns the kinds that may reach a stack value before an instruction runs. <paramref name="depth" /> counts
    ///     places below the top of the stack.
    /// </summary>
    public ObjectKinds Reaching(CilMethodBody body, CilInstruction consumer, int depth)
    {
        return ReachOf(body, consumer, depth).Kinds;
    }

    /// <summary>
    ///     Returns the kinds, arrays and classes that may reach the stack value <paramref name="depth" /> places below
    ///     the top.
    /// </summary>
    public Reached ReachOf(CilMethodBody body, CilInstruction consumer, int depth)
    {
        Reached reached = new(ObjectKinds.None, NewArrays(), NewClasses(), NewClasses());
        if (StackOf(body).Sources(consumer, depth) is not { } sources) return Unknown(reached);

        foreach (var source in sources)
        {
            if (!_nodes.TryGetValue(AddressedKey(body, source) ?? source, out var node)) return Unknown(reached);

            reached = reached with { Kinds = reached.Kinds | _held[node] };
            if (_arrays[node] is { } arrays) reached.Arrays.AddAll(arrays);
            if (_classes[node] is { } classes) reached.Classes.AddAll(classes);
            if (_boxes[node] is { } boxes) reached.Boxes.AddAll(boxes);
        }

        return reached;
    }

    public ObjectKinds Reaching(FieldDefinition field)
    {
        return _nodes.TryGetValue(field, out var node) ? _held[node] : ObjectKinds.None;
    }

    private void Read()
    {
        foreach (var method in _dispatch.Entered())
        {
            foreach (var parameter in ParametersOf(method))
                Returned(Slot(parameter), parameter.ParameterType);

            Flow(Returned(method), _escaped);
        }

        foreach (var method in _module.GetAllTypes().SelectMany(type => type.Methods))
        {
            if (method.CilMethodBody is not { } body) continue;

            var stack = StackOf(body);
            foreach (var instruction in body.Instructions)
            {
                Produced(stack, instruction);
                Consumed(method, stack, instruction);
            }
        }
    }

    private void Produced(StackProducers stack, CilInstruction instruction)
    {
        if (instruction.GetStackPushCount() == 0) return;

        var value = Value(stack, instruction);
        switch (instruction.OpCode.Code)
        {
            case CilCode.Ldnull:
                return;
            case CilCode.Ldstr:
                Hold(value, ObjectKinds.String);
                return;
            case CilCode.Newarr when stack.TypeOf(instruction) is SzArrayTypeSignature array:
                Hold(value, Made(ObjectKinds.EngineArray, array), element: array.BaseType);
                return;
            // A body specialized over a class can box a reference. That leaves the reference unchanged.
            case CilCode.Box when instruction.Operand is ITypeDefOrRef { } reference
                                  && reference.ResolveDefinition() is { IsValueType: false }:
                FlowFrom(stack, instruction, 0, value);
                return;
            case CilCode.Box when instruction.Operand is ITypeDefOrRef boxed:
                var program = OwnDefinitions.FindType(boxed) is { IsValueType: true } own
                              && ReferenceEquals(own.DeclaringModule, _module)
                    ? own
                    : null;
                Hold(value, Made(ObjectKinds.Boxed, boxed.ToTypeSignature(true)), boxed: program,
                    hostBox: program is null);
                return;
            case CilCode.Newobj when DelegateShape.IsDelegateConstructor(instruction.Operand as IMethodDescriptor):
                Hold(value, ObjectKinds.Delegate);
                return;
            case CilCode.Newobj when OwnClass(instruction) is { } made:
                Hold(value, ObjectKinds.Own, made: made);
                return;
            case CilCode.Newobj when IsFrameworkConstructor(instruction):
                Hold(value, FrameworkMade(stack.TypeOf(instruction)));
                return;
            case CilCode.Ldelem_Ref or CilCode.Ldelem:
                Flow(_elements, value);
                return;
            case CilCode.Castclass or CilCode.Isinst or CilCode.Unbox_Any:
            case CilCode.Call when IsMark(instruction):
                FlowFrom(stack, instruction, 0, value);
                return;
            case CilCode.Call or CilCode.Callvirt when _dispatch.Targets(instruction) is { Count: > 0 } targets:
                foreach (var target in targets) Flow(Returned(target), value);
                return;
        }

        if (SlotRead(stack.Body, instruction) is { } slot) Flow(slot, value);
        else if (instruction.OpCode.Code is CilCode.Call or CilCode.Callvirt or CilCode.Newobj or CilCode.Ldfld
                 or CilCode.Ldsfld)
            Returned(value, stack.TypeOf(instruction));
        else Hold(value, ObjectKinds.All);

        // An activator can create an object of one of the module's classes.
        if (instruction.Operand is IMethodDescriptor { DeclaringType: { } maker }
            && maker.IsTypeOf("System", "Activator"))
            Hold(value, ObjectKinds.Own);
    }

    private void Consumed(MethodDefinition method, StackProducers stack, CilInstruction instruction)
    {
        var body = stack.Body;
        switch (instruction.OpCode.Code)
        {
            case CilCode.Call or CilCode.Callvirt or CilCode.Newobj when !IsMark(instruction):
                Arguments(stack, instruction);
                return;
            case CilCode.Stfld or CilCode.Stsfld:
                FlowFrom(stack, instruction, 0, OwnField(instruction.Operand) is { } field ? Slot(field) : _escaped);
                return;
            case CilCode.Throw:
                FlowFrom(stack, instruction, 0, _escaped);
                return;
            case CilCode.Stelem_Ref or CilCode.Stelem:
                FlowFrom(stack, instruction, 0, _elements);
                return;
            case CilCode.Stind_Ref or CilCode.Stobj:
                StoredThrough(stack, instruction);
                return;
            case CilCode.Ldelema when instruction.Operand is ITypeDefOrRef element:
                Hold(_elements, _bounds.Admitted(element.ToTypeSignature(false)));
                return;
            case CilCode.Ret when method.Signature?.ReturnType.IsVoid() == false:
                FlowFrom(stack, instruction, 0, Returned(method));
                return;

            // Writes through the address of a slot are not tracked. The slot may contain anything its type allows.
            case CilCode.Ldloca or CilCode.Ldloca_S:
                Hold(Slot(instruction.GetLocalVariable(body.LocalVariables)), ObjectKinds.All);
                return;
            case CilCode.Ldarga or CilCode.Ldarga_S when body.Owner is { } owner:
                Hold(Slot(instruction.GetParameter(owner.Parameters)), ObjectKinds.All);
                return;
            case CilCode.Ldflda or CilCode.Ldsflda when OwnField(instruction.Operand) is { } addressed:
                Hold(Slot(addressed), ObjectKinds.All);
                return;
        }

        if (instruction.IsStloc())
            FlowFrom(stack, instruction, 0, Slot(instruction.GetLocalVariable(body.LocalVariables)));
        else if (instruction.IsStarg() && body.Owner is { } owner)
            FlowFrom(stack, instruction, 0, Slot(instruction.GetParameter(owner.Parameters)));
    }

    private void Arguments(StackProducers stack, CilInstruction call)
    {
        var targets = _dispatch.Targets(call);
        if (targets.Count == 0)
        {
            Passed(stack, call);
            return;
        }

        foreach (var target in targets)
        {
            var parameters = target.Parameters;
            for (var at = 0; at < parameters.Count; at++)
                FlowFrom(stack, call, parameters.Count - 1 - at, Slot(parameters[at]));

            if (parameters.ThisParameter is not { } receiver) continue;

            if (call.OpCode.Code == CilCode.Newobj) Hold(Slot(receiver), ObjectKinds.Own, made: target.DeclaringType);
            else FlowFrom(stack, call, parameters.Count, Slot(receiver));
        }
    }

    // A rewrite's identity mark disappears in lowering. Each mark passes its own value through and shares nothing with
    // other marks.
    private static bool IsMark(CilInstruction call)
    {
        return call.Operand is IMethodDescriptor marked
               && (HostObjectMark.IsHeld(marked) || HostObjectMark.IsOwned(marked));
    }

    // A framework member may keep and return its receiver and any argument except callbacks it only runs and delegates
    // it invokes. Passing the address of a slot lets its contents escape. Passing a struct lets its delegates escape.
    private void Passed(StackProducers stack, CilInstruction call)
    {
        if (call.Operand is not IMethodDescriptor { Signature: { } signature } called) return;

        var context = GenericContext.FromMethod(called);
        var parameters = signature.ParameterTypes;
        for (var at = 0; at < parameters.Count; at++)
        {
            if (PassedDelegates.IsDelegate(parameters[at])) continue;

            Escape(stack, call, parameters.Count - 1 - at);
            if (parameters[at].InstantiateGenericTypes(context) is { IsValueType: true } carried
                && ObjectBounds.MentionsDelegate(carried))
                Hold(_escaped, ObjectKinds.Delegate);
        }

        if (signature.HasThis && call.OpCode.Code != CilCode.Newobj && !IsInvoke(called))
            Escape(stack, call, parameters.Count);
    }

    // A store through the address of a module slot is already covered. The host may read what is stored through any
    // other address.
    private void StoredThrough(StackProducers stack, CilInstruction store)
    {
        if (stack.Sources(store, 1) is { } addresses
            && addresses.All(address => AddressedSlot(stack.Body, address) is not null))
            return;

        FlowFrom(stack, store, 0, _escaped);
    }

    private void Escape(StackProducers stack, CilInstruction call, int depth)
    {
        FlowFrom(stack, call, depth, _escaped);
        foreach (var source in stack.Sources(call, depth) ?? [])
            if (AddressedSlot(stack.Body, source) is { } slot)
                Flow(slot, _escaped);
    }

    // A value the host returns with a delegate type may be one of the module's delegates. A returned array is copied
    // into an engine array.
    private void Returned(int value, TypeSignature? declared)
    {
        Reached(value);
        if (declared is ArrayBaseTypeSignature) Hold(value, ObjectKinds.EngineArray);
        if (ObjectBounds.MentionsDelegate(declared)) Hold(value, ObjectKinds.Delegate);
    }

    // The host may return its own objects or objects the module passed to it. Module objects arrive here through the
    // escaped node.
    private void Reached(int node)
    {
        Flow(_escaped, node);
        Hold(node, ObjectKinds.Host | ObjectKinds.String);
    }

    private static bool IsInvoke(IMethodDescriptor called)
    {
        return called.Name?.ToString() == "Invoke"
               && (called.DeclaringType as ITypeDefOrRef)?.ToTypeSignature(false) is { } owner
               && PassedDelegates.IsDelegate(owner);
    }

    private static bool IsFrameworkConstructor(CilInstruction creation)
    {
        return creation.Operand is IMethodDescriptor { DeclaringType: ITypeDefOrRef made }
               && OwnDefinitions.FindType(made) is null;
    }

    // A framework constructor never returns an object the program passed in. One built over a delegate type may run
    // equality checks on its delegate.
    private static ObjectKinds FrameworkMade(TypeSignature? made)
    {
        var kind = made?.IsTypeOf("System", "String") == true ? ObjectKinds.String : ObjectKinds.Host;

        return ObjectBounds.MentionsDelegate(made) ? kind | ObjectKinds.Delegate : kind;
    }

    private TypeDefinition? OwnClass(CilInstruction creation)
    {
        return creation.Operand is IMethodDescriptor constructor
               && OwnDefinitions.FindType(constructor.DeclaringType as ITypeDefOrRef) is { IsValueType: false } made
               && made.DeclaringModule == _module
            ? made
            : null;
    }

    // A value passed by address is the object in its slot. The slot is only looked up because a node created after the
    // solve would be empty.
    private object? AddressedKey(CilMethodBody body, CilInstruction producer)
    {
        return producer.OpCode.Code switch
        {
            CilCode.Ldloca or CilCode.Ldloca_S => producer.GetLocalVariable(body.LocalVariables),
            CilCode.Ldarga or CilCode.Ldarga_S when body.Owner is { } owner => producer.GetParameter(owner.Parameters),
            CilCode.Ldflda or CilCode.Ldsflda when OwnField(producer.Operand) is { } field => field,
            _ => null
        };
    }

    private int? AddressedSlot(CilMethodBody body, CilInstruction producer)
    {
        return producer.OpCode.Code switch
        {
            CilCode.Ldloca or CilCode.Ldloca_S => Slot(producer.GetLocalVariable(body.LocalVariables)),
            CilCode.Ldarga or CilCode.Ldarga_S when body.Owner is { } owner =>
                Slot(producer.GetParameter(owner.Parameters)),
            CilCode.Ldflda or CilCode.Ldsflda when OwnField(producer.Operand) is { } field => Slot(field),
            _ => null
        };
    }

    // An array or box whose comparison may reach a delegate counts as a delegate.
    private static ObjectKinds Made(ObjectKinds kind, TypeSignature type)
    {
        return ObjectBounds.MayHoldDelegate(type) ? kind | ObjectKinds.Delegate : kind;
    }

    private int? SlotRead(CilMethodBody body, CilInstruction instruction)
    {
        if (instruction.IsLdloc()) return Slot(instruction.GetLocalVariable(body.LocalVariables));
        if (instruction.IsLdarg() && body.Owner is { } owner) return Slot(instruction.GetParameter(owner.Parameters));
        if (instruction.OpCode.Code is CilCode.Ldfld or CilCode.Ldsfld && OwnField(instruction.Operand) is { } field)
            return Slot(field);

        return null;
    }

    private FieldDefinition? OwnField(object? operand)
    {
        return operand is IFieldDescriptor descriptor
               && descriptor.ContextModule?.RuntimeContext is { } context
               && descriptor.TryResolve(context, out var field)
               && field.DeclaringModule == _module
            ? field
            : null;
    }

    private void FlowFrom(StackProducers stack, CilInstruction consumer, int depth, int target)
    {
        if (stack.Sources(consumer, depth) is not { } sources)
        {
            Hold(target, ObjectKinds.All);
            return;
        }

        foreach (var source in sources) Flow(Value(stack, source), target);
    }

    private void Solve()
    {
        Stack<int> pending = new(Enumerable.Range(0, _held.Count).Where(node => _held[node] != ObjectKinds.None));
        while (pending.TryPop(out var node))
            foreach (var next in _flows[node])
            {
                var added = _held[node] & _bound[next] & ~_held[next];
                _held[next] |= added;

                var grew = added != ObjectKinds.None;
                if (_arrays[node] is { } arrays && _bound[next].HasFlag(ObjectKinds.EngineArray))
                    grew |= ArraysOf(next).AddAll(arrays);
                if (_classes[node] is { } classes && _bound[next].HasFlag(ObjectKinds.Own))
                    grew |= ClassesOf(next).AddAll(Bounded(classes, _declared[next]));
                if (_boxes[node] is { } boxes && _bound[next].HasFlag(ObjectKinds.Boxed))
                    grew |= BoxesOf(next).AddAll(boxes);
                if (grew) pending.Push(next);
            }
    }

    // A value of unstated type can only be an object when the opcode pushes a reference or a call result.
    private int Value(StackProducers stack, CilInstruction instruction)
    {
        var type = stack.TypeOf(instruction);
        var bound = type is not null
            ? _bounds.Admitted(type)
            : instruction.OpCode.StackBehaviourPush is CilStackBehaviour.PushRef or CilStackBehaviour.VarPush
                ? ObjectKinds.All
                : ObjectKinds.None;

        return Node(instruction, bound, type);
    }

    private int Slot(CilLocalVariable local)
    {
        return Node(local, _bounds.Admitted(local.VariableType), local.VariableType);
    }

    private int Slot(Parameter parameter)
    {
        return Node(parameter, _bounds.Admitted(parameter.ParameterType), parameter.ParameterType);
    }

    private int Slot(FieldDefinition field)
    {
        return Node(field, _bounds.Admitted(field.Signature?.FieldType), field.Signature?.FieldType);
    }

    private int Returned(MethodDefinition method)
    {
        return Node(method, _bounds.Admitted(method.Signature?.ReturnType), method.Signature?.ReturnType);
    }

    private int Node(object key, ObjectKinds bound, TypeSignature? declared = null)
    {
        if (_nodes.TryGetValue(key, out var node)) return node;

        node = _bound.Count;
        _nodes[key] = node;
        _bound.Add(bound);
        _declared.Add(declared is TypeDefOrRefSignature { Type: TypeDefinition type }
                      && ReferenceEquals(type.DeclaringModule, _module) && TypeHierarchy.HoldsOnlyObjects(type)
            ? type
            : null);
        _held.Add(ObjectKinds.None);
        _flows.Add([]);
        _arrays.Add(null);
        _classes.Add(null);
        _boxes.Add(null);
        return node;
    }

    // A null element or type records an untracked allocation. A box of a framework value contains no struct of the
    // program.
    private void Hold(int node, ObjectKinds kinds, TypeSignature? element = null, TypeDefinition? made = null,
        TypeDefinition? boxed = null, bool hostBox = false)
    {
        var held = kinds & _bound[node];
        _held[node] |= held;
        if (held.HasFlag(ObjectKinds.EngineArray)) ArraysOf(node).Add(element);
        if (held.HasFlag(ObjectKinds.Boxed) && !hostBox) BoxesOf(node).Add(boxed);
        if (!held.HasFlag(ObjectKinds.Own)) return;

        var classes = NewClasses();
        classes.Add(made);
        ClassesOf(node).AddAll(Bounded(classes, _declared[node]));
    }

    // Only classes assignable to the declared type are kept. An untracked allocation becomes every concrete module
    // class assignable to it.
    private Allocations<TypeDefinition> Bounded(Allocations<TypeDefinition> classes, TypeDefinition? declared)
    {
        if (declared is null) return classes;

        var bounded = NewClasses();
        foreach (var made in classes.Made)
            if (TypeHierarchy.Inherits(made, declared))
                bounded.Add(made);

        if (classes.Any)
            foreach (var concrete in ConcreteOf(declared))
                bounded.Add(concrete);

        return bounded;
    }

    private IReadOnlyList<TypeDefinition> ConcreteOf(TypeDefinition declared)
    {
        if (_concrete.TryGetValue(declared, out var known)) return known;

        List<TypeDefinition> concrete =
        [
            .. _module.GetAllTypes().Where(type => type is { IsInterface: false, IsAbstract: false, IsValueType: false }
                                                   && TypeHierarchy.Inherits(type, declared))
        ];
        _concrete[declared] = concrete;

        return concrete;
    }

    private Allocations<TypeSignature> ArraysOf(int node)
    {
        return _arrays[node] ??= NewArrays();
    }

    private Allocations<TypeDefinition> ClassesOf(int node)
    {
        return _classes[node] ??= NewClasses();
    }

    private Allocations<TypeDefinition> BoxesOf(int node)
    {
        return _boxes[node] ??= NewClasses();
    }

    private static Allocations<TypeSignature> NewArrays()
    {
        return new Allocations<TypeSignature>(SignatureComparer.Default);
    }

    private static Allocations<TypeDefinition> NewClasses()
    {
        return new Allocations<TypeDefinition>(ReferenceEqualityComparer.Instance);
    }

    // A value without a node may be any allocation of any kind.
    private static Reached Unknown(Reached reached)
    {
        reached.Arrays.Add(null);
        reached.Classes.Add(null);
        reached.Boxes.Add(null);
        return reached with { Kinds = ObjectKinds.All };
    }

    private void Flow(int from, int to)
    {
        _flows[from].Add(to);
    }

    private static StackProducers StackOf(CilMethodBody body)
    {
        return LiftedBody.Of(body).Stack;
    }

    private static IEnumerable<Parameter> ParametersOf(MethodDefinition method)
    {
        return method.Parameters.ThisParameter is { } receiver
            ? method.Parameters.Prepend(receiver)
            : method.Parameters;
    }
}
