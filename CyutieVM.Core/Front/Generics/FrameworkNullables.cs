using System.Runtime.CompilerServices;
using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Metadata.Extensions;
using CyutieVM.Core.Front.Reflection;

namespace CyutieVM.Core.Front.Generics;

/// <summary>Decides whether an owned struct can replace a module's nullables.</summary>
internal static class FrameworkNullables
{
    public const string FullName = "System.Nullable`1";

    // The members of the owned struct. A module that compares nullables keeps the framework's because Equals is
    // missing.
    private static readonly HashSet<string> OwnedMembers = new(StringComparer.Ordinal)
    {
        ".ctor", "get_HasValue", "get_Value", "GetValueOrDefault", "ToString", "GetHashCode"
    };

    private static readonly ConditionalWeakTable<ModuleDefinition, object> Owning = new();

    private static readonly HashSet<string> NoDelegates = new(StringComparer.Ordinal);

    public static void Own(ModuleDefinition module)
    {
        Owning.AddOrUpdate(module, Owning);
    }

    /// <summary>
    ///     Determines whether a type is a nullable that only passes to or from the framework as a box or null.
    /// </summary>
    public static bool IsBoxed(TypeSignature? type)
    {
        return IsNullable(type)
               && ((GenericInstanceTypeSignature)type!).GenericType is IModuleProvider { ContextModule: { } module }
               && Owning.TryGetValue(module, out _);
    }

    public static bool IsNullable(TypeSignature? type)
    {
        return type is GenericInstanceTypeSignature generic && generic.GenericType.IsTypeOf("System", "Nullable`1");
    }

    /// <summary>
    ///     Determines whether a module must keep the framework's nullable because it tests one as a type, calls a
    ///     member the owned struct lacks, nests one where it cannot box or binds such a member other than through a
    ///     delegate.
    /// </summary>
    public static bool MustKeepFramework(
        ModuleDefinition module, IReadOnlySet<string> crossingTuples, IReadOnlySet<string> delegates)
    {
        foreach (var type in module.GetAllTypes())
        foreach (var method in type.Methods)
        {
            if (OverridesFramework(type, method)) return true;
            if (method.CilMethodBody is not { } body) continue;

            var code = body.Instructions;
            for (var at = 0; at < code.Count; at++)
                if (!IsTypeName(code, at) && MustKeepFramework(code[at], crossingTuples, delegates))
                    return true;
        }

        return false;
    }

    /// <summary>Determines whether the instruction at an index is the token of a <c>typeof</c>.</summary>
    public static bool IsTypeName(IList<CilInstruction> code, int at)
    {
        return code[at].OpCode.Code == CilCode.Ldtoken && at + 1 < code.Count
               && code[at + 1] is { OpCode.Code: CilCode.Call, Operand: IMethodDescriptor { Name: { } name } called }
               && name == "GetTypeFromHandle" && called.DeclaringType?.IsTypeOf("System", "Type") == true;
    }

    /// <summary>
    ///     Returns the framework delegate types with a nullable that the module passes to framework members.
    /// </summary>
    public static HashSet<string> CrossingDelegates(ModuleDefinition module, IReadOnlySet<string> crossingTuples)
    {
        HashSet<string> crossing = new(StringComparer.Ordinal);
        foreach (var type in module.GetAllTypes())
        foreach (var method in type.Methods)
        {
            if (method.CilMethodBody is not { } body) continue;

            foreach (var instruction in body.Instructions)
                if (FrameworkMember(instruction, crossingTuples, NoDelegates) is { } member
                    && Instantiated(member) is { } signature)
                    foreach (var parameter in signature.ParameterTypes)
                        CollectDelegates(parameter, crossing);
        }

        return crossing;
    }

    /// <summary>
    ///     Returns the module methods those delegates are made over. The result is null if one is made over anything
    ///     else.
    /// </summary>
    public static HashSet<MethodDefinition>? BoundTargets(ModuleDefinition module, IReadOnlySet<string> delegates)
    {
        HashSet<MethodDefinition> bound = new(ReferenceEqualityComparer.Instance);
        if (delegates.Count == 0) return bound;

        foreach (var type in module.GetAllTypes())
        foreach (var method in type.Methods)
        {
            if (method.CilMethodBody is not { } body) continue;

            var code = body.Instructions;
            for (var at = 0; at < code.Count; at++)
            {
                if (code[at] is not { OpCode.Code: CilCode.Newobj, Operand: IMethodDescriptor made }
                    || made.DeclaringType is not TypeSpecification { Signature: { FullName: { } name } }
                    || !delegates.Contains(name))
                    continue;

                if (at == 0 || code[at - 1] is not { OpCode.Code: CilCode.Ldftn, Operand: MethodDefinition target }
                            || target.CilMethodBody is null || target.GenericParameters.Count > 0
                            || target.DeclaringType is not { GenericParameters.Count: 0 }
                            || !ReferenceEquals(target.DeclaringModule, module))
                    return null;

                bound.Add(target);
            }
        }

        return bound;
    }

    /// <summary>Determines whether a framework generic keeps the framework's nullable in its type arguments.</summary>
    public static bool KeepsNullable(GenericInstanceTypeSignature generic, IReadOnlySet<string> delegates)
    {
        if (generic.FullName is { } name && delegates.Contains(name)) return true;

        // The async rewrite owns the tasks, builders and awaiters of the state machine.
        var space = generic.GenericType.Namespace?.ToString();
        if (space is "System.Threading.Tasks" or "System.Runtime.CompilerServices") return false;

        if (IsNullable(generic) || FrameworkTuples.IsTuple(generic) || PassedDelegates.IsDelegate(generic)
            || ConstructedTypeCloner.IsRebuiltCollection(generic))
            return false;

        return generic.GenericType is not TypeDefinition
               && generic.GenericType.ResolveDefinition() is { IsInterface: false, IsByRefLike: false };
    }

    /// <summary>
    ///     Returns the instantiated signature of a framework call with a nullable parameter or an unowned nullable
    ///     result. Other calls give null.
    /// </summary>
    public static MethodSignature? FramedSignature(
        CilInstruction instruction, IReadOnlySet<string> crossingTuples, IReadOnlySet<string> delegates)
    {
        if (instruction.OpCode.Code is not (CilCode.Call or CilCode.Callvirt or CilCode.Newobj)) return null;
        if (FrameworkMember(instruction, crossingTuples, delegates) is not { } member) return null;
        if (Instantiated(member) is not { } signature) return null;

        var returnsValue = instruction.OpCode.Code != CilCode.Newobj && IsNullable(signature.ReturnType);

        return returnsValue || signature.ParameterTypes.Any(IsNullable) ? signature : null;
    }

    private static bool MustKeepFramework(
        CilInstruction instruction, IReadOnlySet<string> crossingTuples, IReadOnlySet<string> delegates)
    {
        if (instruction.OpCode.Code is CilCode.Unbox or CilCode.Isinst or CilCode.Castclass or CilCode.Ldtoken
            && instruction.Operand is TypeSpecification { Signature: { } named }
            && Mentions(named) && !IsKeptType(named, delegates))
            return true;

        var member = MemberOf(instruction.Operand);
        if (member is null || RunsInEngine(member, crossingTuples, delegates) || IsOwnGeneric(member)) return false;

        var declaring = member.DeclaringType is TypeSpecification { Signature: { } declared } ? declared : null;
        if (declaring is not null && IsNullable(declaring))
            return !OwnedMembers.Contains(member.Name?.ToString() ?? string.Empty);

        if (member.Signature is FieldSignature field) return Mentions(field.FieldType);
        if (declaring is not null && Mentions(declaring) && !IsKeptType(declaring, delegates)) return true;
        if (instruction.Operand is MethodSpecification { Signature: { } generic }
            && generic.TypeArguments.Any(argument => !IsNullable(argument) && Mentions(argument)))
            return true;
        if (Instantiated(instruction.Operand as IMethodDescriptor) is not { } signature) return false;

        return CarriesNested(signature.ReturnType, delegates)
               || signature.ParameterTypes.Any(parameter => CarriesNested(parameter, delegates));
    }

    // A nullable in a signature is passed as a box only when it appears directly or as an argument of a type that keeps
    // it.
    private static bool CarriesNested(TypeSignature type, IReadOnlySet<string> delegates)
    {
        return !IsNullable(type) && Mentions(type) && !IsKeptType(type, delegates);
    }

    private static bool IsKeptType(TypeSignature type, IReadOnlySet<string> delegates)
    {
        return type is GenericInstanceTypeSignature generic
               && KeepsNullable(generic, delegates)
               && generic.TypeArguments.All(argument => IsNullable(argument) || !Mentions(argument));
    }

    // Overrides and implementations of framework members keep the signature the framework binds.
    private static bool OverridesFramework(TypeDefinition type, MethodDefinition method)
    {
        if (!method.IsVirtual || method.Signature is not { } signature
                              || !(Mentions(signature.ReturnType) || signature.ParameterTypes.Any(Mentions)))
            return false;

        return (!method.IsNewSlot && IsFramework(type.BaseType, type))
               || type.Interfaces.Any(implemented => IsFramework(implemented.Interface, type));
    }

    private static bool IsFramework(ITypeDefOrRef? declared, TypeDefinition type)
    {
        if (declared is null || declared.IsTypeOf("System", "Object") || declared.IsTypeOf("System", "ValueType"))
            return false;
        if (declared is TypeSpecification { Signature: GenericInstanceTypeSignature generic }
            && ConstructedTypeCloner.IsRebuiltCollection(generic))
            return false;

        return declared.ResolveDefinition() is not { } definition
               || !ReferenceEquals(definition.DeclaringModule, type.DeclaringModule);
    }

    /// <summary>Determines whether the framework implements a member.</summary>
    public static bool IsCrossingMember(
        IMethodDescriptor descriptor, IReadOnlySet<string> crossingTuples, IReadOnlySet<string> delegates)
    {
        return MemberOf(descriptor) is { } member
               && !RunsInEngine(member, crossingTuples, delegates) && !IsOwnGeneric(member)
               && !(member.DeclaringType is TypeSpecification { Signature: { } declared } && IsNullable(declared));
    }

    private static IMethodDescriptor? FrameworkMember(
        CilInstruction instruction, IReadOnlySet<string> crossingTuples, IReadOnlySet<string> delegates)
    {
        return instruction.Operand is IMethodDescriptor descriptor
               && IsCrossingMember(descriptor, crossingTuples, delegates)
            ? descriptor
            : null;
    }

    private static MemberReference? MemberOf(object? operand)
    {
        return operand switch
        {
            MemberReference reference => reference,
            MethodSpecification { Method: MemberReference reference } => reference,
            _ => null
        };
    }

    private static MethodSignature? Instantiated(IMethodDescriptor? member)
    {
        var reference = MemberOf(member);
        if (reference?.Signature is not MethodSignature signature) return null;

        var owner = reference.DeclaringType is TypeSpecification { Signature: GenericInstanceTypeSignature generic }
            ? generic
            : null;
        var instance = (member as MethodSpecification)?.Signature;
        var instantiated = signature.InstantiateGenericTypes(new GenericContext(owner, instance));

        return IsOpen(instantiated.ReturnType) || instantiated.ParameterTypes.Any(IsOpen) ? null : instantiated;
    }

    private static void CollectDelegates(TypeSignature type, HashSet<string> crossing)
    {
        if (type is not GenericInstanceTypeSignature generic) return;

        if (PassedDelegates.IsDelegate(generic) && generic.TypeArguments.Any(Mentions) && generic.FullName is { } name)
            crossing.Add(name);
        foreach (var argument in generic.TypeArguments) CollectDelegates(argument, crossing);
    }

    private static bool RunsInEngine(
        MemberReference member, IReadOnlySet<string> crossingTuples, IReadOnlySet<string> delegates)
    {
        // Owned code implements queries, interpolated string holes, rebuilt collections, owned value tuples and engine
        // delegate members.
        if (member.DeclaringType is { } declaring
            && (declaring.IsTypeOf("System.Linq", "Enumerable")
                || declaring.IsTypeOf("System.Runtime.CompilerServices", "DefaultInterpolatedStringHandler")))
            return true;

        return member.DeclaringType is TypeSpecification { Signature: GenericInstanceTypeSignature owner }
               && (ConstructedTypeCloner.IsRebuiltCollection(owner)
                   || (PassedDelegates.IsDelegate(owner) && owner.FullName is { } name && !delegates.Contains(name))
                   || (FrameworkTuples.IsTuple(owner) && owner.FullName is { } tuple
                       && !crossingTuples.Contains(tuple)));
    }

    private static bool IsOwnGeneric(MemberReference member)
    {
        return member.DeclaringType is TypeSpecification
        {
            Signature: GenericInstanceTypeSignature { GenericType: TypeDefinition }
        };
    }

    private static bool Mentions(TypeSignature signature)
    {
        return Names(signature, IsNullable);
    }

    // An open signature is no type the framework could receive.
    private static bool IsOpen(TypeSignature signature)
    {
        return Names(signature, static type => type is GenericParameterSignature);
    }

    private static bool Names(TypeSignature signature, Func<TypeSignature, bool> named)
    {
        return named(signature)
               || (signature is GenericInstanceTypeSignature generic
                   && generic.TypeArguments.Any(argument => Names(argument, named)))
               || (signature is TypeSpecificationSignature wrapper && Names(wrapper.BaseType, named));
    }
}
