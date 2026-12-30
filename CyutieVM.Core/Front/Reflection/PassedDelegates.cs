using System.Runtime.CompilerServices;
using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Front.Arrays;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Front.Generics;
using CyutieVM.Core.Front.Metadata;
using CyutieVM.Core.Front.Metadata.Extensions;
using CyutieVM.Core.Front.Structs;

namespace CyutieVM.Core.Front.Reflection;

/// <summary>Reads the delegate types a module makes and passes to the framework.</summary>
internal static class PassedDelegates
{
    private static readonly ConditionalWeakTable<ModuleDefinition, HashSet<string>> Constructed = new();

    /// <summary>Returns every such delegate type of a module in the order first referenced.</summary>
    public static IReadOnlyList<TypeSignature> Of(ModuleDefinition module)
    {
        HashSet<string> constructed = new(StringComparer.Ordinal);
        var engineMade = ConstructedIn(module);
        List<(TypeSignature Delegate, string Name)> passed = [];
        HashSet<string> seen = new(StringComparer.Ordinal);

        foreach (var type in module.GetAllTypes())
        foreach (var method in type.Methods)
        {
            if (method.CilMethodBody is not { } body) continue;

            foreach (var instruction in body.Instructions)
            {
                if (instruction.Operand is not IMethodDescriptor called) continue;

                if (HostDelegatesRewrite.IsHostDelegateEntry(called)
                    && called.Signature?.ParameterTypes is [{ FullName: { } passedName } entry]
                    && seen.Add(passedName))
                    passed.Add((entry, passedName));

                if (instruction.OpCode.Code == CilCode.Newobj && DelegateShape.IsDelegateConstructor(called)
                                                               && called.DeclaringType?.FullName is { } made)
                    constructed.Add(made);

                if (instruction.OpCode.Code is not (CilCode.Call or CilCode.Callvirt or CilCode.Newobj)) continue;
                if (OwnDefinitions.FindMethod(called) is not null) continue;
                if (called.Signature is not { } signature) continue;
                if (IsEngineInvoke(engineMade, called)) continue;
                if (called.DeclaringType is { } owner
                    && (owner.IsTypeOf("System.Threading", "Interlocked")
                        || owner.IsTypeOf("System.Threading", "Volatile")))
                    continue;

                var generics = AsmResolver.DotNet.Signatures.GenericContext.FromMethod(called);
                if (signature.ParameterTypes != null)
                    foreach (var parameter in signature.ParameterTypes)
                    {
                        var declared = parameter.InstantiateGenericTypes(generics);
                        if (declared.FullName is not { } name) continue;
                        if (ConstructedTypeCloner.TakesCloneElement(called, declared)) continue;
                        if (!seen.Add(name)) continue;
                        if (IsDelegate(declared)) passed.Add((declared, name));
                    }
            }
        }

        return
        [
            .. passed
                .Where(one => constructed.Contains(one.Name) && CanPass(one.Delegate))
                .Select(one => one.Delegate)
        ];
    }

    public static HashSet<string> ConstructedNames(ModuleDefinition module)
    {
        HashSet<string> names = new(StringComparer.Ordinal);
        foreach (var type in module.GetAllTypes())
        foreach (var method in type.Methods)
        {
            if (method.CilMethodBody is not { } body) continue;

            foreach (var instruction in body.Instructions)
                if (instruction is { OpCode.Code: CilCode.Newobj, Operand: IMethodDescriptor called }
                    && DelegateShape.IsDelegateConstructor(called)
                    && called.DeclaringType?.FullName is { } made)
                    names.Add(made);
        }

        return names;
    }

    /// <summary>
    ///     Determines whether a delegate type can be passed to the host as a delegate that calls into the engine.
    /// </summary>
    public static bool CanBePassed(TypeSignature declared, IReadOnlySet<string> constructed)
    {
        return declared.FullName is { } name
               && constructed.Contains(name)
               && !GenericMentions.In(declared)
               && IsDelegate(declared)
               && OwnDefinitions.FindType(declared.ToTypeDefOrRef()) is null
               && CanPass(declared);
    }

    /// <summary>Determines whether a module constructs a delegate of a type under any type arguments.</summary>
    public static bool IsConstructedBy(ModuleDefinition module, TypeSignature passed)
    {
        var open = passed is GenericInstanceTypeSignature instance
            ? instance.GenericType.FullName
            : passed.FullName;

        return open is not null && Constructed.GetValue(module, ConstructedIn).Contains(open);
    }

    public static bool ConstructsAny(ModuleDefinition module)
    {
        return Constructed.GetValue(module, ConstructedIn).Count > 0;
    }

    /// <summary>Returns the invoke signature of a delegate type with type arguments not substituted.</summary>
    public static MethodSignature? OpenInvokeOf(TypeSignature passed)
    {
        return Resolved(passed)?.Methods.FirstOrDefault(one => one.Name == DelegateShape.InvokeName)?.Signature;
    }

    public static MethodSignature? InvokeOf(TypeSignature passed)
    {
        if (Resolved(passed) is not { } definition) return null;
        if (definition.Methods.FirstOrDefault(one => one.Name == DelegateShape.InvokeName) is not { Signature: { } invoke })
            return null;

        var generics = passed is GenericInstanceTypeSignature instance
            ? new AsmResolver.DotNet.Signatures.GenericContext(instance, null)
            : default(AsmResolver.DotNet.Signatures.GenericContext);

        return new MethodSignature(
            invoke.Attributes,
            invoke.ReturnType.InstantiateGenericTypes(generics),
            invoke.ParameterTypes.Select(parameter => parameter.InstantiateGenericTypes(generics)));
    }

    public static bool IsDelegate(TypeSignature declared)
    {
        if (declared is not (TypeDefOrRefSignature { IsValueType: false } or GenericInstanceTypeSignature { IsValueType: false }))
            return false;

        // Delegate and MulticastDelegate are excluded because no program delegate is one of them.
        return Resolved(declared) is { IsDelegate: true } definition && !FrameworkTypes.IsDelegateBase(definition);
    }

    private static bool IsEngineInvoke(HashSet<string> engineMade, IMethodDescriptor called)
    {
        return called.Name?.ToString() == DelegateShape.InvokeName
               && OpenName(called.DeclaringType) is { } open
               && engineMade.Contains(open);
    }

    private static bool CanPass(TypeSignature passed)
    {
        if (InvokeOf(passed) is not { } invoke) return false;

        return (invoke.ReturnType.IsVoid() || IsPassedAsWord(invoke.ReturnType))
               && invoke.ParameterTypes.All(IsPassedAsWord);
    }

    private static bool IsPassedAsWord(TypeSignature declared)
    {
        // The engine reads a host made array of objects through the host's object.
        if (MetadataFacts.IsHostObjectSlot(declared)) return true;

        // Any other array is copied by the routines that copy a framework call's arrays.
        if (declared is SzArrayTypeSignature)
            return ArrayMarshalSynthesis.ElementOf(declared) is not null && !ArrayMarshalSynthesis.CopiesAsList(declared);
        if (declared is ByReferenceTypeSignature or PointerTypeSignature or ArrayTypeSignature
            or GenericParameterSignature)
            return false;
        if (declared.ElementType is ElementType.Boolean or ElementType.Char or ElementType.I1 or ElementType.U1
            or ElementType.I2 or ElementType.U2 or ElementType.I4 or ElementType.U4 or ElementType.I8
            or ElementType.U8 or ElementType.R4 or ElementType.R8 or ElementType.String or ElementType.Object)
            return true;

        // A module object passed to a callback reaches the host as its holder and a module enum as its number.
        return declared.ToTypeDefOrRef() is TypeDefinition own
            ? own is { IsValueType: false, IsInterface: false } or { IsEnum: true } || ImplementedOnlyByClasses(own)
            : HostObjectTypes.IsPassedAsHostObject(declared);
    }

    private static bool ImplementedOnlyByClasses(TypeDefinition contract)
    {
        if (!contract.IsInterface) return false;

        var implementers = TypeHierarchy.Implementers(contract);

        return implementers.Count > 0 && implementers.All(type => !type.IsValueType);
    }

    private static HashSet<string> ConstructedIn(ModuleDefinition module)
    {
        HashSet<string> constructed = new(StringComparer.Ordinal);
        foreach (var type in module.GetAllTypes())
        foreach (var method in type.Methods)
        {
            if (method.CilMethodBody is not { } body) continue;

            foreach (var instruction in body.Instructions)
                if (instruction is { OpCode.Code: CilCode.Newobj, Operand: IMethodDescriptor called }
                    && DelegateShape.IsDelegateConstructor(called)
                    && OpenName(called.DeclaringType) is { } open)
                    constructed.Add(open);
        }

        return constructed;
    }

    private static string? OpenName(ITypeDescriptor? type)
    {
        return type is TypeSpecification { Signature: GenericInstanceTypeSignature instance }
            ? instance.GenericType.FullName
            : type?.FullName;
    }

    private static TypeDefinition? Resolved(TypeSignature declared)
    {
        if (declared.GetUnderlyingTypeDefOrRef() is not { } named) return null;

        named.Resolve((named as IModuleProvider)?.ContextModule?.RuntimeContext, out TypeDefinition? definition);

        return definition;
    }
}
