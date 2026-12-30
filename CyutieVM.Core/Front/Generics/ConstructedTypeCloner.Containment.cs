using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Collections;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Cil.Patterns;
using CyutieVM.Core.Front.Cil;

namespace CyutieVM.Core.Front.Generics;

// Drops the framework's non-generic interfaces from program classes that never reach the framework. The host then
// cannot call into them.
internal sealed partial class ConstructedTypeCloner
{
    private const string ObjectName = "System.Object";
    private const string NonGenericEnumerable = "System.Collections.IEnumerable";

    private void StripHostInterfaces()
    {
        if (_templateClones.Count == 0) return;

        var starts = SequenceClasses();
        if (starts.Count == 0) return;

        var inside = InsideSet(starts);
        List<(TypeDefinition Type, MethodImplementation Impl)> removed = [];
        foreach (var type in starts)
        foreach (var impl in type.MethodImplementations)
            if (IsHostName(impl.Declaration?.DeclaringType?.FullName))
                removed.Add((type, impl));

        var dead = DeadBodies(starts, removed);
        if (ReachesHost(inside, dead)) return;

        foreach (var (type, impl) in removed)
            type.MethodImplementations.Remove(impl);

        foreach (var type in starts)
            foreach (var one in type.Interfaces.Where(one => IsHostName(one.Interface?.FullName)).ToList())
                type.Interfaces.Remove(one);

        foreach (var method in dead)
            RemoveMethod(method);
    }

    private HashSet<TypeDefinition> SequenceClasses()
    {
        HashSet<TypeDefinition> starts = new(ReferenceEqualityComparer.Instance);
        foreach (var type in _module.GetAllTypes())
            if (!type.IsInterface
                && !IsTemplateCode(type)
                && type.Interfaces.Any(one => one.Interface is TypeDefinition contract && IsSequenceInterface(contract)))
                starts.Add(type);

        return starts;
    }

    // Collects the classes a sequence typed value can be with the bases and program interfaces they are viewed through.
    private HashSet<TypeDefinition> InsideSet(HashSet<TypeDefinition> starts)
    {
        HashSet<TypeDefinition> inside = new(ReferenceEqualityComparer.Instance);
        foreach (var type in _module.GetAllTypes())
        {
            if (!ChainOf(type).Any(starts.Contains)) continue;

            foreach (var level in ChainOf(type))
            {
                inside.Add(level);
                foreach (var one in level.Interfaces)
                    if (one.Interface is TypeDefinition contract)
                        inside.Add(contract);
            }
        }

        return inside;
    }

    private static IEnumerable<TypeDefinition> ChainOf(TypeDefinition type)
    {
        for (var level = type; level is not null; level = level.BaseType as TypeDefinition)
            yield return level;
    }

    // The non-generic member bodies that no instruction or other implementation row refers to.
    private HashSet<MethodDefinition> DeadBodies(
        HashSet<TypeDefinition> starts, List<(TypeDefinition Type, MethodImplementation Impl)> removed)
    {
        HashSet<MethodDefinition> used = new(ReferenceEqualityComparer.Instance);
        foreach (var type in _module.GetAllTypes())
        {
            foreach (var impl in type.MethodImplementations)
                if (!(starts.Contains(type) && IsHostName(impl.Declaration?.DeclaringType?.FullName))
                    && impl.Body is MethodDefinition body)
                    used.Add(body);

            foreach (var method in type.Methods)
            {
                if (method.CilMethodBody is not { } code) continue;

                foreach (var instruction in code.Instructions)
                    switch (instruction.Operand)
                    {
                        case MethodDefinition named: used.Add(named); break;
                        case MethodSpecification { Method: MethodDefinition generic }: used.Add(generic); break;
                    }
            }
        }

        HashSet<MethodDefinition> dead = new(ReferenceEqualityComparer.Instance);
        foreach (var (_, impl) in removed)
            if (impl.Body is MethodDefinition body && !used.Contains(body))
                dead.Add(body);

        return dead;
    }

    private static void RemoveMethod(MethodDefinition method)
    {
        if (method.DeclaringType is not { } owner) return;

        foreach (var property in owner.Properties.ToList())
        {
            foreach (var semantics in property.Semantics.Where(one => ReferenceEquals(one.Method, method)).ToList())
                property.Semantics.Remove(semantics);

            if (property.Semantics.Count == 0) owner.Properties.Remove(property);
        }

        owner.Methods.Remove(method);
    }

    private bool ReachesHost(HashSet<TypeDefinition> inside, HashSet<MethodDefinition> dead)
    {
        foreach (var type in _module.GetAllTypes())
        {
            if (_templates.Contains(type)) continue;

            foreach (var method in type.Methods)
            {
                if (method.CilMethodBody is not { } body || dead.Contains(method)) continue;

                var stack = LiftedBody.Of(body).Stack;
                for (var at = 0; at < body.Instructions.Count; at++)
                    if (ReachesHostAt(method, stack, at, inside))
                        return true;
            }
        }

        return false;
    }

    private bool ReachesHostAt(MethodDefinition method, StackProducers stack, int at, HashSet<TypeDefinition> inside)
    {
        var body = stack.Body;
        var instruction = body.Instructions[at];
        switch (instruction.OpCode.Code)
        {
            case CilCode.Calli:
                return true;

            case CilCode.Call or CilCode.Callvirt or CilCode.Newobj when instruction.Operand is IMethodDescriptor
            {
                Signature: { } declared
            } called:
                var signature = Instantiated(called, declared);
                var count = signature.ParameterTypes.Count;
                for (var place = 0; place < count; place++)
                    if (IsHostSlot(signature.ParameterTypes[place])
                        && MayBeSequence(stack, at, count - 1 - place, inside))
                        return true;

                return instruction.OpCode.Code != CilCode.Newobj
                       && signature.HasThis
                       && called.Name != ".ctor"
                       && IsHostName(called.DeclaringType?.FullName)
                       && MayBeSequence(stack, at, count, inside);

            case CilCode.Ret:
                return IsHostSlot(method.Signature?.ReturnType) && MayBeSequence(stack, at, 0, inside);

            case CilCode.Stfld or CilCode.Stsfld when instruction.Operand is IFieldDescriptor { Signature: { } field }:
                return IsHostSlot(field.FieldType) && MayBeSequence(stack, at, 0, inside);

            case CilCode.Stind_Ref:
                return MayBeSequence(stack, at, 0, inside);

            case CilCode.Stelem_Ref:
                return (ElementOf(stack, at, 2) is not { } element || IsHostSlot(element))
                       && MayBeSequence(stack, at, 0, inside);

            case CilCode.Castclass or CilCode.Isinst when instruction.Operand is ITypeDefOrRef target:
                return IsHostName(target.FullName) && MayBeSequence(stack, at, 0, inside);

            default:
                if (instruction.IsStarg() && instruction.Operand is Parameter parameter)
                    return IsHostSlot(parameter.ParameterType) && MayBeSequence(stack, at, 0, inside);

                return instruction.IsStloc()
                       && IsHostSlot(instruction.GetLocalVariable(body.LocalVariables).VariableType)
                       && MayBeSequence(stack, at, 0, inside);
        }
    }

    // An unknown value counts as a sequence.
    private bool MayBeSequence(StackProducers stack, int at, int depth, HashSet<TypeDefinition> inside)
    {
        if (stack.Find(at, depth) is not { } producer) return true;

        switch (producer.OpCode.Code)
        {
            case CilCode.Ldnull or CilCode.Ldstr or CilCode.Ldtoken or CilCode.Ldftn or CilCode.Box or CilCode.Newarr:
                return false;

            case CilCode.Castclass or CilCode.Isinst or CilCode.Unbox_Any:
                return producer.Operand is not ITypeDefOrRef target || IsSequenceType(target, inside);

            case CilCode.Ldloca or CilCode.Ldloca_S when producer.Operand is CilLocalVariable local:
                return IsInside(local.VariableType, inside);

            case CilCode.Ldarga or CilCode.Ldarga_S when producer.Operand is Parameter parameter:
                return IsInside(parameter.ParameterType, inside);

            case CilCode.Ldflda or CilCode.Ldsflda when producer.Operand is IFieldDescriptor { Signature: { } field }:
                return IsInside(field.FieldType, inside);

            case CilCode.Ldelem_Ref:
                return ElementOf(stack, stack.Body.Instructions.IndexOf(producer), 1) is not { } element
                       || IsInside(element, inside);

            default:
                return StackProducers.TypeOf(producer, stack.Body) is not { } type || IsInside(type, inside);
        }
    }

    private bool IsInside(TypeSignature type, HashSet<TypeDefinition> inside)
    {
        if (type is ByReferenceTypeSignature reference) type = reference.BaseType;

        return type is TypeDefOrRefSignature { Type: { } defined } && IsSequenceType(defined, inside);
    }

    private bool IsSequenceType(ITypeDefOrRef type, HashSet<TypeDefinition> inside)
    {
        return type is TypeDefinition defined && (inside.Contains(defined) || IsSequenceInterface(defined));
    }

    private static TypeSignature? ElementOf(StackProducers stack, int at, int depth)
    {
        return stack.Find(at, depth) is { } array
               && StackProducers.TypeOf(array, stack.Body) is SzArrayTypeSignature elements
            ? elements.BaseType
            : null;
    }

    private static MethodSignature Instantiated(IMethodDescriptor called, MethodSignature declared)
    {
        var owner = called.DeclaringType is TypeSpecification { Signature: GenericInstanceTypeSignature generic }
            ? generic
            : null;
        var arguments = (called as MethodSpecification)?.Signature;

        return owner is null && arguments is null
            ? declared
            : declared.InstantiateGenericTypes(new GenericContext(owner, arguments));
    }

    private static bool IsHostSlot(TypeSignature? slot)
    {
        if (slot is ByReferenceTypeSignature reference) slot = reference.BaseType;

        return slot is GenericParameterSignature || IsHostName(slot?.FullName);
    }

    private static bool IsHostName(string? name)
    {
        return name is ObjectName or NonGenericEnumerable or NonGenericEnumerator or DisposableName;
    }
}
