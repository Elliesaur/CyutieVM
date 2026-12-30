using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Compile.Calls;
using CyutieVM.Core.Front.Metadata;
using CyutieVM.Core.Front.Metadata.Extensions;
using ElementType = AsmResolver.PE.DotNet.Metadata.Tables.ElementType;
using MethodAttributes = AsmResolver.PE.DotNet.Metadata.Tables.MethodAttributes;
using TypeAttributes = AsmResolver.PE.DotNet.Metadata.Tables.TypeAttributes;

namespace CyutieVM.Core.Front.Cil;

/// <summary>Adds the methods a host enters to resume the state machines this program owns.</summary>
internal static class StateMachineResumption
{
    private const string StateMachineInterface = "IAsyncStateMachine";

    private const string TypedSourceInterface = "IValueTaskSource`1";

    private const string PlainSourceInterface = "IValueTaskSource";

    private const int Roles = (int)StateMachineEntryRole.PlainCompleted + 1;

    private const string OwnerName = " resume";

    public static IReadOnlyDictionary<TypeDefinition, MethodDefinition?[]> AddTo(
        ModuleDefinition module, IList<MethodDefinition> entered)
    {
        // A value state machine cannot be entered and is converted to a reference first. Any left over are ones the
        // conversion did not recognize.
        ValueStateMachineRewrite.Apply(module);

        var machines = StateMachines(module);
        if (machines.Count == 0)
            return new Dictionary<TypeDefinition, MethodDefinition?[]>(ReferenceEqualityComparer.Instance);

        var owner = new TypeDefinition(
            null,
            OwnerName,
            TypeAttributes.NotPublic | TypeAttributes.Abstract | TypeAttributes.Sealed
            | TypeAttributes.Class,
            module.CorLibTypeFactory.Object.Type);
        module.TopLevelTypes.Add(owner);

        // Keyed by the type object because the compile regenerates a module's declarations and a name read later may
        // refer to another module.
        var added = new Dictionary<TypeDefinition, MethodDefinition?[]>(ReferenceEqualityComparer.Instance);
        var ordinal = 0;
        foreach (var machine in machines)
        {
            if (AsyncBuilderMarshal.ResumptionOf(machine) is not { } resumes) continue;

            var roles = new MethodDefinition?[Roles];
            roles[(int)StateMachineEntryRole.Resume] = Entering(module, owner, machine, resumes, ordinal++);

            // Only machines the framework reaches through a value task source get these.
            foreach (var (role, member) in SourceMembers(machine))
                roles[(int)role] = Entering(module, owner, machine, member, ordinal++);

            added[machine] = roles;
        }

        foreach (var roles in added.Values)
        foreach (var entry in roles)
            if (entry is not null)
                entered.Add(entry);

        return added;
    }

    private static IEnumerable<(StateMachineEntryRole Role, MethodDefinition Member)> SourceMembers(
        TypeDefinition machine)
    {
        foreach (var implementation in machine.MethodImplementations)
        {
            if (implementation.Body is not MethodDefinition body) continue;
            if (implementation.Declaration is not { } declared) continue;
            if (FrameworkTypes.OpenType(declared.DeclaringType)?.Name?.ToString() is not { } contract) continue;

            var typed = contract == TypedSourceInterface;
            if (!typed && contract != PlainSourceInterface) continue;

            var role = declared.Name?.ToString() switch
            {
                "GetResult" => typed ? StateMachineEntryRole.TypedResult : StateMachineEntryRole.PlainResult,
                "GetStatus" => typed ? StateMachineEntryRole.TypedStatus : StateMachineEntryRole.PlainStatus,
                "OnCompleted" => typed
                    ? StateMachineEntryRole.TypedCompleted
                    : StateMachineEntryRole.PlainCompleted,
                _ => (StateMachineEntryRole?)null
            };

            if (role is { } filled) yield return (filled, body);
        }
    }

    public static bool IsResumption(MethodDefinition method)
    {
        return method.DeclaringType?.Name?.ToString() == OwnerName;
    }

    /// <summary>Reads where each resumption was placed and then removes the machinery from the module.</summary>
    public static IReadOnlyDictionary<TypeDefinition, int[]> Detach(
        ModuleDefinition module,
        IReadOnlyDictionary<TypeDefinition, MethodDefinition?[]> resumptions,
        Dictionary<MethodDefinition, int> entries)
    {
        var addresses = AddressesIn(resumptions, entries);

        foreach (var roles in resumptions.Values)
        foreach (var entry in roles)
        {
            if (entry is null) continue;

            entries.Remove(entry);
            if (entry.DeclaringType is { } owner) module.TopLevelTypes.Remove(owner);
        }

        return addresses;
    }

    public static IReadOnlyDictionary<TypeDefinition, int[]> AddressesIn(
        IReadOnlyDictionary<TypeDefinition, MethodDefinition?[]> resumptions,
        IReadOnlyDictionary<MethodDefinition, int> entries)
    {
        var addresses = new Dictionary<TypeDefinition, int[]>(ReferenceEqualityComparer.Instance);

        foreach (var (machine, roles) in resumptions)
        {
            // The value -1 marks a role without an entry because address zero is a real address.
            var laid = new int[roles.Length];
            Array.Fill(laid, -1);

            for (var role = 0; role < roles.Length; role++)
                if (roles[role] is { } entry
                    && entries.TryGetValue(entry, out var address) && address >= 0)
                    laid[role] = address;

            addresses[machine] = laid;
        }

        return addresses;
    }

    private static MethodDefinition Entering(
        ModuleDefinition module,
        TypeDefinition owner,
        TypeDefinition machine,
        MethodDefinition member,
        int ordinal)
    {
        var declared = member.Signature ?? throw new InvalidOperationException(
            $"'{member.Name}' has no signature and no entry can be written for it.");

        var takes = new List<TypeSignature> { machine.ToTypeSignature() };
        foreach (var parameter in declared.ParameterTypes) takes.Add(Widened(module, parameter));

        var entry = new MethodDefinition(
            $"resume{ordinal}",
            MethodAttributes.Private | MethodAttributes.Static | MethodAttributes.HideBySig,
            MethodSignature.CreateStatic(Widened(module, declared.ReturnType), takes));
        entry.Parameters.PullUpdatesFromMethodSignature();
        owner.Methods.Add(entry);

        // Makes the call legal from outside the declaring type. Members already reachable keep their access because an
        // implicit interface implementation must stay public.
        machine.Attributes = (machine.Attributes & ~TypeAttributes.VisibilityMask)
                             | (machine.DeclaringType is null
                                 ? TypeAttributes.NotPublic
                                 : TypeAttributes.NestedAssembly);
        if ((member.Attributes & MethodAttributes.MemberAccessMask)
            is not (MethodAttributes.Assembly or MethodAttributes.FamilyOrAssembly or MethodAttributes.Public))
            member.Attributes = (member.Attributes & ~MethodAttributes.MemberAccessMask)
                                | MethodAttributes.Assembly;

        var body = new CilMethodBody();
        body.Instructions.Add(CilOpCodes.Ldarg, entry.Parameters[0]);

        for (var i = 0; i < declared.ParameterTypes.Count; i++)
        {
            body.Instructions.Add(CilOpCodes.Ldarg, entry.Parameters[i + 1]);

            if (IsShort(declared.ParameterTypes[i])) body.Instructions.Add(CilOpCodes.Conv_I2);
        }

        // A sealed class gets a direct call. A virtual call to a framework interface member would have no dispatch
        // entry and be refused.
        body.Instructions.Add(
            machine is { IsSealed: true, IsValueType: false } ? CilOpCodes.Call : CilOpCodes.Callvirt,
            member);
        body.Instructions.Add(CilOpCodes.Ret);
        body.Instructions.CalculateOffsets();
        entry.CilMethodBody = body;

        return entry;
    }

    private static TypeSignature Widened(ModuleDefinition module, TypeSignature declared)
    {
        return IsShort(declared) || declared.IsEnum() ? module.CorLibTypeFactory.Int32 : declared;
    }

    private static bool IsShort(TypeSignature declared)
    {
        return declared is CorLibTypeSignature { ElementType: ElementType.I2 };
    }

    private static IReadOnlyList<TypeDefinition> StateMachines(ModuleDefinition module)
    {
        List<TypeDefinition> machines = [];
        var hostMade = HostObjectsRewrite.InnerHostClasses(module);
        foreach (var type in module.GetAllTypes())
        {
            // The host has no object for a struct state machine and the call is refused. A class that a level below
            // creates on the host is resumed through its CLR members.
            if (type.IsValueType || hostMade.Contains(type)) continue;

            foreach (var implemented in type.Interfaces)
                if (implemented.Interface?.Name?.ToString() == StateMachineInterface)
                {
                    machines.Add(type);

                    break;
                }
        }

        return machines;
    }
}
