using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Compile.Calls;
using CyutieVM.Core.Front.Cil.Extensions;
using CyutieVM.Core.Front.Metadata.Extensions;
using CyutieVM.Core.Front.Rewriting;

namespace CyutieVM.Core.Front.Cil;

/// <summary>
///     Replaces a framework call with <c>out</c> or <c>ref</c> arguments with one host call that returns the result and
///     argument values together.
/// </summary>
internal sealed class OutCallRewrite : IInputRewrite
{
    private const int MostResults = 6;

    private readonly Dictionary<string, MethodDefinition> _made = [];

    public void Apply(RewriteContext context)
    {
        var module = context.Module;
        // Shims are skipped because they make the framework calls themselves.
        var bodies = module.GetAllTypes()
            .Where(type => !HostShims.IsHolder(type))
            .SelectMany(type => type.Methods)
            .Select(method => method.CilMethodBody)
            .OfType<CilMethodBody>()
            .Where(body => body.Instructions.Any(instruction => ShapeOf(instruction) is not null))
            .ToList();
        foreach (var body in bodies) Rewrite(module, context.Shims, body);
    }

    // Rewrites `call M(.., &a, &b)` to `call Adapter(.., a, b)` and stores the returned items back to their places.
    private void Rewrite(ModuleDefinition module, HostShims shims, CilMethodBody body)
    {
        var instructions = body.Instructions;
        instructions.ExpandMacros();

        for (var at = 0; at < instructions.Count; at++)
        {
            var call = instructions[at];
            if (ShapeOf(call) is not { } shape) continue;

            (var places, at) = PlacesOf(body, at, shape);

            var result = ResultTypeOf(module, shape);
            var held = new CilLocalVariable(result);
            body.LocalVariables.Add(held);
            instructions[at].Become(CilOpCodes.Call, AdapterFor(module, shims, shape, result));

            var next = at + 1;
            instructions.Insert(next++, new CilInstruction(CilOpCodes.Stloc, held));
            var first = shape.Returns ? 2 : 1;
            for (var one = 0; one < places.Count; one++)
            {
                var place = places[one];
                if (place.Through is not null)
                    instructions.Insert(next++, new CilInstruction(CilOpCodes.Ldloc, place.Slot));
                instructions.Insert(next++, new CilInstruction(CilOpCodes.Ldloc, held));
                instructions.Insert(next++, new CilInstruction(CilOpCodes.Callvirt, Item(result, first + one)));
                instructions.Insert(next++, place.Through is { } type
                    ? new CilInstruction(CilOpCodes.Stobj, type.ToTypeDefOrRef())
                    : new CilInstruction(CilOpCodes.Stloc, place.Slot));
            }

            if (shape.Returns)
            {
                instructions.Insert(next++, new CilInstruction(CilOpCodes.Ldloc, held));
                instructions.Insert(next++, new CilInstruction(CilOpCodes.Callvirt, Item(result, 1)));
            }

            at = next - 1;
        }

        instructions.OptimizeMacros();
    }

    private static (List<Place> Places, int Call) PlacesOf(CilMethodBody body, int at, Shape shape)
    {
        if (DirectLocals(body.Instructions, at, shape) is { } loads)
        {
            foreach (var load in loads) load.BecomeValueLoad();

            return ([.. loads.Select(load => new Place((CilLocalVariable)load.Operand!, null))], at);
        }

        List<Place> places =
            [.. shape.Values.Select(value => new Place(new CilLocalVariable(value.MakeByReferenceType()), value))];
        foreach (var place in places) body.LocalVariables.Add(place.Slot);

        return (places, Spill(body.Instructions, at, places));
    }

    private static List<CilInstruction>? DirectLocals(CilInstructionCollection instructions, int at, Shape shape)
    {
        var count = shape.Values.Count;
        if (at < count) return null;

        List<CilInstruction> loads = [.. instructions.Skip(at - count).Take(count)];

        return loads.Zip(shape.Values).All(pair =>
            pair.First is { OpCode.Code: CilCode.Ldloca, Operand: CilLocalVariable local }
            && SignatureComparer.Default.Equals(local.VariableType, pair.Second))
            ? loads
            : null;
    }

    // The last address is on top of the stack. The call instruction becomes the first store so that a branch to it
    // still runs every store. Returns the new index of the call.
    private static int Spill(CilInstructionCollection instructions, int at, List<Place> places)
    {
        var call = instructions[at];
        var moved = new CilInstruction(call.OpCode, call.Operand);
        call.Become(CilOpCodes.Stloc, places[^1].Slot);

        List<CilInstruction> spill = [];
        for (var one = places.Count - 2; one >= 0; one--)
            spill.Add(new CilInstruction(CilOpCodes.Stloc, places[one].Slot));
        foreach (var place in places)
        {
            spill.Add(new CilInstruction(CilOpCodes.Ldloc, place.Slot));
            spill.Add(new CilInstruction(CilOpCodes.Ldobj, place.Through!.ToTypeDefOrRef()));
        }

        spill.Add(moved);
        instructions.InsertRange(at + 1, spill);

        return at + spill.Count;
    }

    private MethodDefinition AdapterFor(
        ModuleDefinition module, HostShims shims, Shape shape, GenericInstanceTypeSignature result)
    {
        var key = shape.Reference.FullName;
        if (_made.TryGetValue(key, out var known)) return known;

        var method = shims.Add("Answer",
            MethodSignature.CreateStatic(result, [.. shape.Parameters, .. shape.Values]),
            $"the host makes the call to {shape.Reference.FullName} and returns the result with the values of its out "
            + "or ref arguments because the host returns no address");
        var body = method.CilMethodBody!;
        var slots = shape.Values.Select(value => new CilLocalVariable(value)).ToList();
        foreach (var slot in slots) body.LocalVariables.Add(slot);

        var il = body.Instructions;
        var taken = shape.Parameters.Count;
        for (var one = 0; one < slots.Count; one++)
        {
            il.Add(CilOpCodes.Ldarg, method.Parameters[taken + one]);
            il.Add(CilOpCodes.Stloc, slots[one]);
        }

        foreach (var parameter in method.Parameters.Take(taken))
            il.Add(CilOpCodes.Ldarg, parameter);
        foreach (var slot in slots)
            il.Add(CilOpCodes.Ldloca, slot);

        il.Add(shape.Instance ? CilOpCodes.Callvirt : CilOpCodes.Call, shape.Reference);
        foreach (var slot in slots)
            il.Add(CilOpCodes.Ldloc, slot);

        TypeSignature[] items =
            [.. result.TypeArguments.Select((_, at) => new GenericParameterSignature(GenericParameterType.Type, at))];
        il.Add(CilOpCodes.Newobj, result.ToTypeDefOrRef().CreateMemberReference(
            ".ctor", MethodSignature.CreateInstance(module.CorLibTypeFactory.Void, items)));
        il.Add(CilOpCodes.Ret);

        _made[key] = method;

        return method;
    }

    private static GenericInstanceTypeSignature ResultTypeOf(ModuleDefinition module, Shape shape)
    {
        TypeSignature[] items = shape.Returns ? [shape.Returned, .. shape.Values] : [.. shape.Values];

        return module.CorLibTypeFactory.CorLibScope
            .CreateTypeReference("System", $"Tuple`{items.Length}")
            .MakeGenericInstanceType(false, items);
    }

    private static MemberReference Item(GenericInstanceTypeSignature result, int item)
    {
        return result.ToTypeDefOrRef().CreateMemberReference(
            $"get_Item{item}",
            MethodSignature.CreateInstance(new GenericParameterSignature(GenericParameterType.Type, item - 1)));
    }

    private static Shape? ShapeOf(CilInstruction instruction)
    {
        if (instruction.OpCode.Code is not (CilCode.Call or CilCode.Callvirt)
            || instruction.Operand is not MemberReference { Signature: MethodSignature signature } reference
            || signature.ParameterTypes.Count == 0
            || signature.ParameterTypes[^1] is not ByReferenceTypeSignature)
            return null;

        GenericInstanceTypeSignature? generic = null;
        string declared;
        switch (reference.Parent)
        {
            case TypeSpecification { Signature: GenericInstanceTypeSignature instance }:
                generic = instance;
                declared = instance.GenericType.FullName ?? string.Empty;
                break;
            case TypeReference named:
                declared = named.FullName ?? string.Empty;
                break;
            default:
                return null;
        }

        // Atomic members, async builders and monitors are handled elsewhere. A value type's member takes its receiver
        // by address.
        if (AtomicIntrinsic.OperationOf(reference) is not null
            || AsyncBuilderMarshal.IsBuilder(reference.DeclaringType)
            || declared == "System.Threading.Monitor"
            || signature.HasThis && !IsClassMember(reference, generic))
            return null;

        TypeSignature Own(TypeSignature type)
        {
            return generic is null ? type : type.InstantiateGenericTypes(GenericContext.FromType(generic));
        }

        // Only trailing by-reference parameters count. A tuple has room for six of them beside the result.
        var outs = signature.ParameterTypes.Reverse().TakeWhile(parameter => parameter is ByReferenceTypeSignature)
            .Count();
        if (outs > MostResults) return null;

        List<TypeSignature> parameters = [];
        if (signature.HasThis) parameters.Add(generic ?? ((ITypeDefOrRef)reference.Parent).ToTypeSignature(false));
        parameters.AddRange(signature.ParameterTypes.SkipLast(outs).Select(Own));
        List<TypeSignature> values =
            [.. signature.ParameterTypes.TakeLast(outs).Select(one => Own(((ByReferenceTypeSignature)one).BaseType))];
        var returned = Own(signature.ReturnType);

        return parameters.Concat(values).Append(returned).All(HostCanName)
            ? new Shape(reference, signature.HasThis, parameters, values, returned)
            : null;
    }

    private static bool IsClassMember(MemberReference reference, GenericInstanceTypeSignature? generic)
    {
        return generic is not null
            ? !generic.IsValueType
            : reference.Parent is ITypeDefOrRef owner && owner.IsClass();
    }

    // Adapters run on the host. They can take framework types, program enums as numbers and program classes as
    // stand-ins. Program structs, ref structs and interpolated string handlers cannot be passed.
    private static bool HostCanName(TypeSignature type)
    {
        return type switch
        {
            _ when type.IsRefStruct() || IsHandler(type) => false,
            GenericInstanceTypeSignature generic => generic.GenericType is not TypeDefinition
                                                    && generic.TypeArguments.All(HostCanName),
            TypeDefOrRefSignature { Type: TypeDefinition own } => own.IsEnum || !own.IsValueType,
            ByReferenceTypeSignature or PointerTypeSignature or GenericParameterSignature
                or FunctionPointerTypeSignature => false,
            TypeSpecificationSignature wrapper => HostCanName(wrapper.BaseType),
            _ => true
        };
    }

    private static bool IsHandler(TypeSignature type)
    {
        return type.GetUnderlyingTypeDefOrRef()?.ResolveDefinition()
            is { } definition && definition.HasCustomAttribute(
                "System.Runtime.CompilerServices", "InterpolatedStringHandlerAttribute");
    }

    // Through is the value's type when Slot is a by-reference local and null otherwise.
    private sealed record Place(CilLocalVariable Slot, TypeSignature? Through);

    private sealed class Shape
    {
        public Shape(
            MemberReference reference, bool instance, List<TypeSignature> parameters, List<TypeSignature> values,
            TypeSignature returned)
        {
            Reference = reference;
            Instance = instance;
            Parameters = parameters;
            Values = values;
            Returned = returned;
        }

        public MemberReference Reference { get; }

        public bool Instance { get; }

        public List<TypeSignature> Parameters { get; }

        public List<TypeSignature> Values { get; }

        public TypeSignature Returned { get; }

        public bool Returns => Returned.ElementType != ElementType.Void;
    }
}
