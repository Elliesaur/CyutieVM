using System.Runtime.CompilerServices;
using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Collections;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Compile.Calls;
using CyutieVM.Core.Compile.Layout;
using CyutieVM.Core.Front.Arrays;
using CyutieVM.Core.Front.Cil.Patterns;
using CyutieVM.Core.Front.Generics;
using CyutieVM.Core.Front.Metadata;
using CyutieVM.Core.Front.Metadata.Extensions;
using CyutieVM.Core.Front.Reflection;
using CyutieVM.Core.Front.Structs;

namespace CyutieVM.Core.Front.Cil;

internal static class MetadataFacts
{
    private static readonly HashSet<string> ArrayInstanceOf =
    [
        "System.Object",
        "System.Array",
        "System.ICloneable",
        "System.Collections.IEnumerable",
        "System.Collections.ICollection",
        "System.Collections.IList",
        "System.Collections.IStructuralComparable",
        "System.Collections.IStructuralEquatable",
        "System.Collections.Generic.IEnumerable`1",
        "System.Collections.Generic.ICollection`1",
        "System.Collections.Generic.IList`1",
        "System.Collections.Generic.IReadOnlyCollection`1",
        "System.Collections.Generic.IReadOnlyList`1"
    ];

    // The arrays that each module's code allocates in engine memory.
    private static readonly ConditionalWeakTable<ModuleDefinition, AllocatedArrays> Allocated = new();

    internal static bool TryShapedTypeIds(CilInstruction instruction,
        IReadOnlyDictionary<TypeDefinition, TypeShape> objectShapes, SpecializedTypes specializedTypes,
        out IReadOnlyList<int> ids, out string? refusal)
    {
        ids = [];
        refusal = null;

        if (instruction.Operand is not ITypeDefOrRef operand)
        {
            refusal = "the instruction has no type operand";
            return false;
        }

        if (specializedTypes.DefinitionOf(operand) is not { } target)
        {
            refusal = $"'{operand.FullName}' is not a type this module declares";
            return false;
        }

        var found = new List<int>();
        foreach (var (candidate, shape) in objectShapes)
        {
            if (candidate.IsInterface || candidate.IsValueType || !Satisfies(candidate, target)) continue;

            if (!shape.Layout.IsPolymorphic)
            {
                refusal = $"'{candidate.FullName}' satisfies '{target.FullName}' and has no header to carry a key";
                return false;
            }

            found.Add(shape.TypeId);
        }

        if (found.Count == 0)
        {
            refusal = $"no type this whole program allocates satisfies '{target.FullName}' and no object can ever "
                      + "carry a key the test would accept";
            return false;
        }

        found.Sort();
        ids = found;

        return true;
    }

    private static bool Satisfies(TypeDefinition candidate, TypeDefinition target)
    {
        for (var level = candidate; level is not null; level = level.BaseType as TypeDefinition)
        {
            if (ReferenceEquals(level, target)) return true;

            foreach (var implementation in level.Interfaces)
                if (implementation.Interface is TypeDefinition contract
                    && (ReferenceEquals(contract, target) || Satisfies(contract, target)))
                    return true;
        }

        return false;
    }

    internal static bool TryShapedTypeId(CilInstruction instruction,
        IReadOnlyDictionary<TypeDefinition, TypeShape> objectShapes, SpecializedTypes specializedTypes,
        out int typeId, out string? refusal)
    {
        typeId = 0;
        refusal = null;

        if (instruction.Operand is not ITypeDefOrRef operand)
        {
            refusal = "the instruction has no type operand";
            return false;
        }

        if (specializedTypes.DefinitionOf(operand) is not { } definition)
        {
            refusal = $"'{operand.FullName}' is not a type this module declares";
            return false;
        }

        if (!objectShapes.TryGetValue(definition, out var shape))
        {
            refusal = $"'{definition.FullName}' was never shaped by this whole program and no object carries a key for "
                      + "it";
            return false;
        }

        if (!shape.Layout.IsPolymorphic)
        {
            refusal = $"'{definition.FullName}' has no header to carry a key because nothing about it is dispatched";
            return false;
        }

        if (!definition.IsSealed && HasShapedDerivedType(definition, objectShapes))
        {
            refusal = $"'{definition.FullName}' has a shaped derived type that a key compare would miss because it "
                      + "tests for exactly one type";
            return false;
        }

        typeId = shape.TypeId;
        return true;
    }

    internal static bool TryFrameworkTypeIndex(
        CilInstruction instruction,
        ExternalResolver? externals,
        out int typeIndex,
        out string? refusal)
    {
        typeIndex = 0;
        refusal = null;
        if (externals is null) return false;
        if (instruction.Operand is not ITypeDefOrRef target) return false;
        if (OwnDefinitions.FindType(target) is not null) return false;
        if (target.FullName is not { } targetName) return false;

        if (!IsHostOnlyType(target))
        {
            refusal = $"a reference this program allocates could be an instance of '{targetName}' and the host cannot "
                      + "read one to decide";
            return false;
        }

        return TryHostTypeIndex(target, externals, out typeIndex, out refusal);
    }

    /// <summary>Resolves an <c>isinst</c> against a framework type that program types also satisfy.</summary>
    internal static bool TryMixedTypeTest(
        CilInstruction instruction,
        ExternalResolver? externals,
        IReadOnlyDictionary<TypeDefinition, TypeShape> objectShapes,
        out int typeIndex,
        out IReadOnlyList<int> ids,
        out string? refusal)
    {
        typeIndex = 0;
        ids = [];
        refusal = null;
        if (externals is null) return false;
        if (instruction.Operand is not ITypeDefOrRef target || target.FullName is not { } targetName) return false;
        if (OwnDefinitions.FindType(target) is not null) return false;
        if (ArrayInstanceOf.Contains(targetName)) return false;
        if (target is not IModuleProvider { ContextModule: { } module }) return false;

        var isInterface = target.ResolveDefinition() is { IsInterface: true };
        List<int> found = [];
        foreach (var declared in module.GetAllTypes())
        {
            if (declared.IsInterface || !IsAssignableTo(declared, targetName)) continue;

            // Behind an interface a struct is an object of the class that holds it.
            if (declared.IsValueType && isInterface) continue;

            if (declared.IsValueType || declared.GenericParameters.Count > 0)
            {
                refusal = $"'{declared.FullName}' satisfies '{targetName}' and no one key names every value of it";
                return false;
            }

            if (!objectShapes.TryGetValue(declared, out var shape)) continue;

            if (!shape.Layout.IsPolymorphic)
            {
                refusal = $"'{declared.FullName}' satisfies '{targetName}' and has no header to carry a key";
                return false;
            }

            found.Add(shape.TypeId);
        }

        if (!TryHostTypeIndex(target, externals, out typeIndex, out refusal)) return false;

        found.Sort();
        ids = found;

        return true;
    }

    /// <summary>
    ///     Resolves a type test against a program class whose objects a level beneath may create on the host.
    /// </summary>
    internal static bool TryHostTypeTest(
        CilInstruction instruction,
        ExternalResolver? externals,
        IReadOnlyDictionary<TypeDefinition, TypeShape> objectShapes,
        out int typeIndex,
        out IReadOnlyList<int> ids)
    {
        typeIndex = 0;
        ids = [];
        if (externals is null) return false;
        if (instruction.Operand is not ITypeDefOrRef operand) return false;
        if (OwnDefinitions.FindType(operand) is not { DeclaringModule: { } module } target) return false;

        var made = HostObjectsRewrite.InnerHostClasses(module);
        if (!made.Any(type => Satisfies(type, target))) return false;
        if (NameForHost(target) is not { } reference) return false;

        List<int> found = [];
        foreach (var (candidate, shape) in objectShapes)
        {
            if (candidate.IsInterface || made.Contains(candidate) || !Satisfies(candidate, target)) continue;

            // An object without a header has no key to test.
            if (!shape.Layout.IsPolymorphic) return false;

            found.Add(shape.TypeId);
        }

        found.Sort();
        typeIndex = externals.ResolveType(new ExternalTypeInfo(reference, target));
        ids = found;

        return true;
    }

    internal static bool TryHostTypeIndex(
        ITypeDefOrRef target,
        ExternalResolver? externals,
        out int typeIndex,
        out string? refusal)
    {
        typeIndex = 0;
        refusal = null;
        if (externals is null) return false;

        if (OwnDefinitions.FindType(target) is not null)
        {
            refusal = $"this module declares '{target.FullName}' and this compile may have dissolved its values into "
                      + "cells the host cannot read";
            return false;
        }

        if (NameForHost(target) is not { } reference)
        {
            refusal = $"'{target.FullName}' is a shape the host boundary cannot name";
            return false;
        }

        typeIndex = externals.ResolveType(new ExternalTypeInfo(reference, target));
        return true;
    }

    internal static bool LoadsOnlyHostObjects(CilInstruction instruction)
    {
        if (instruction.Operand is not IFieldDescriptor field) return false;

        var declared = field.Signature?.FieldType;

        return IsFromHost(declared) || IsFrameworkGenericClass(declared);
    }

    // A generic class with no program subclass can only be a host object. An interface also needs value or sealed
    // arguments to rule out variance.
    private static bool IsFrameworkGenericClass(TypeSignature? declared)
    {
        if (declared is not GenericInstanceTypeSignature { IsValueType: false, GenericType: TypeReference open } generic
            || open.ResolveDefinition() is not { IsDelegate: false } definition
            || open is not IModuleProvider { ContextModule: { } module }
            || open.FullName is not { } openName)
            return false;

        if (!definition.IsInterface) return !module.GetAllTypes().Any(type => DerivesFrom(type, openName));

        return generic.TypeArguments.All(IsInvariantArgument)
               && !(ArrayInstanceOf.Contains(openName)
                    && Allocated.GetValue(module, AllocatedArrays.Of).MayBeInEngine(generic.TypeArguments[0]))
               && generic.FullName is { } instanceName
               && !module.GetAllTypes().Any(type => IsAssignableTo(type, instanceName)
                                                     || (type.GenericParameters.Count > 0
                                                         && ImplementsOpen(type, openName)));
    }

    private static bool IsInvariantArgument(TypeSignature argument)
    {
        return argument.IsValueType
               || argument is CorLibTypeSignature { ElementType: ElementType.String }
               || argument.ToTypeDefOrRef()?.ResolveDefinition() is { IsSealed: true };
    }

    private static bool ImplementsOpen(TypeDefinition type, string openName)
    {
        return type.Interfaces.Any(one => one.Interface is TypeSpecification
        {
            Signature: GenericInstanceTypeSignature { GenericType.FullName: var name }
        } && name == openName);
    }

    private static bool DerivesFrom(TypeDefinition type, string openName)
    {
        for (var level = type.BaseType; level is not null; level = OwnDefinitions.FindType(level)?.BaseType)
        {
            var named = level is TypeSpecification { Signature: GenericInstanceTypeSignature generic }
                ? generic.GenericType.FullName
                : level.FullName;
            if (named == openName) return true;
        }

        return false;
    }

    internal static bool ReturnsOnlyHostObjects(IMethodDescriptor callee)
    {
        return IsFromHost(callee?.Signature?.ReturnType) || BodyReturnsOnlyHostObjects(callee);
    }

    private static bool BodyReturnsOnlyHostObjects(IMethodDescriptor? callee)
    {
        if (OwnDefinitions.FindMethod(callee) is not { CilMethodBody: { } body } method
            || (method.IsVirtual && !method.IsFinal)
            || method.Signature?.ReturnType is not { IsValueType: false })
            return false;

        var stack = LiftedBody.Of(body).Stack;
        var returns = body.Instructions.Where(instruction => instruction.OpCode.Code == CilCode.Ret).ToList();

        return returns.Count > 0
               && returns.All(ret => stack.Producers(ret, 0) is { Count: > 0 } producers
                                     && producers.All(IsHostMadeProducer));
    }

    private static bool IsHostMadeProducer(CilInstruction producer)
    {
        return producer.OpCode.Code switch
        {
            CilCode.Ldfld or CilCode.Ldsfld => LoadsOnlyHostObjects(producer),
            CilCode.Newobj => producer.Operand is IMethodDescriptor made
                              && OwnDefinitions.FindMethod(made) is null
                              && !DelegateShape.IsDelegateConstructor(made),
            CilCode.Ldstr => true,
            _ => false
        };
    }

    internal static bool IsHostObjectSlot(TypeSignature? declared)
    {
        return IsFromHost(declared);
    }

    private static bool IsFromHost(TypeSignature? declared)
    {
        // The host makes every object array where the build allows it (ObjectArrayRewrite).
        if (declared is SzArrayTypeSignature { BaseType.ElementType: ElementType.Object } objects)
            return objects.BaseType.GetUnderlyingTypeDefOrRef() is IModuleProvider { ContextModule: { } owner }
                   && HostObjectArrays.Holds(owner);
        if (declared is not { IsValueType: false } named) return false;
        if (named is not (TypeDefOrRefSignature or CorLibTypeSignature)) return false;
        if (named.GetUnderlyingTypeDefOrRef() is not { } target) return false;

        return IsHostOnlyType(target);
    }

    private static bool IsHostOnlyType(ITypeDefOrRef target)
    {
        if (OwnDefinitions.FindType(target) is not null) return false;
        if (target.FullName is not { } targetName || ArrayInstanceOf.Contains(targetName)) return false;
        if (target is not IModuleProvider { ContextModule: { } module }) return false;

        // A slot of a base delegate type or of a delegate type the program constructs may hold a delegate the program
        // made.
        if (FrameworkTypes.IsDelegateBase(target) && PassedDelegates.ConstructsAny(module)) return false;
        if (PassedDelegates.IsConstructedBy(module, target.ToTypeSignature(false))) return false;

        return !module.GetAllTypes().Any(declared => IsAssignableTo(declared, targetName));
    }

    private static ExternalTypeRef? NameForHost(ITypeDefOrRef target)
    {
        if (target is not TypeSpecification specification)
            return target.FullName is { } plain
                ? new ExternalTypeRef((target.Scope as AssemblyReference)?.Name ?? target.Scope?.GetAssembly()?.Name,
                    plain)
                : null;

        if (specification.Signature is not GenericInstanceTypeSignature instance) return null;
        if (instance.GenericType is TypeDefinition) return null;
        if (instance.GenericType.FullName is not { } open) return null;

        var arguments = new string[instance.TypeArguments.Count];
        for (var i = 0; i < arguments.Length; i++)
        {
            if (instance.TypeArguments[i] is GenericParameterSignature) return null;
            if (instance.TypeArguments[i].FullName is not { } argument) return null;
            arguments[i] = argument;
        }

        var scope = instance.GenericType.Scope;
        return new ExternalTypeRef(
            (scope as AssemblyReference)?.Name ?? scope?.GetAssembly()?.Name,
            open,
            string.Join(ExternalMethodRef.ParameterSeparator, arguments));
    }

    // Framework base classes are followed too. Each level applies the generic arguments of the level below to get the
    // actual instantiation.
    private static bool IsAssignableTo(TypeDefinition declared, string targetName)
    {
        var context = default(AsmResolver.DotNet.Signatures.GenericContext);
        for (var type = declared; type is not null;)
        {
            foreach (var implemented in type.Interfaces)
                if (implemented.Interface?.ToTypeSignature(false).InstantiateGenericTypes(context).FullName
                    == targetName)
                    return true;

            if (type.BaseType?.ToTypeSignature(false).InstantiateGenericTypes(context) is not { } level) return false;
            if (level.FullName == targetName) return true;

            context = level is GenericInstanceTypeSignature generic
                ? AsmResolver.DotNet.Signatures.GenericContext.FromType(generic)
                : default;
            type = OwnDefinitions.FindType(type.BaseType) ?? type.BaseType.ResolveDefinition();
        }

        return false;
    }

    private static bool HasShapedDerivedType(TypeDefinition definition,
        IReadOnlyDictionary<TypeDefinition, TypeShape> objectShapes)
    {
        foreach (var candidate in objectShapes.Keys)
        {
            if (ReferenceEquals(candidate, definition)) continue;
            for (var baseType = OwnDefinitions.FindType(candidate.BaseType);
                 baseType is not null;
                 baseType = OwnDefinitions.FindType(baseType.BaseType))
                if (ReferenceEquals(baseType, definition))
                    return true;
        }

        return false;
    }

    internal static bool HasObjectReceiver(CilInstruction instruction)
    {
        return (instruction.Operand as IFieldDescriptor)?.DeclaringType is TypeDefinition declaring
               && !declaring.IsValueType;
    }

    internal static TypeSignature? SlotType(object? operand)
    {
        return operand switch
        {
            CilLocalVariable local => local.VariableType,
            Parameter parameter => parameter.ParameterType,
            _ => null
        };
    }

    internal static bool IsPlainCall(IMethodDescriptor callee, ConventionPlan? conventions)
    {
        if (DelegateShape.IsInvoke(callee, conventions?.ConstructedDelegates))
            return false;

        if (conventions?.VirtualCallFor(callee) is not null)
            return false;

        // Resolving through the instantiation keeps a member of a constructed generic type from looking like a host
        // member.
        if (OwnDefinitions.FindType(callee.DeclaringType as ITypeDefOrRef) is null)
            return true;

        var definition = callee as MethodDefinition
                         ?? (callee is MemberReference member
                             ? OwnDefinitions.FindMethod(member)
                             : null);

        return definition is { IsVirtual: false };
    }

    internal static int ArgFieldCount(MethodDefinition? method, int argIndex,
        Func<TypeSignature, StructShape?> structShapeOf)
    {
        if (method is null) return 1;
        var paramIndex = method.IsStatic ? argIndex : argIndex - 1;
        if (paramIndex < 0 || paramIndex >= method.Parameters.Count) return 1;
        var paramType = method.Parameters[paramIndex].ParameterType;
        // An empty struct argument must report 0. Counting it as 1 would shift every later argument.
        return structShapeOf(paramType) is { } shape ? StructFieldAccess.LeafFields(shape).Count() : 1;
    }

    internal static int[] FlatArgumentLayout(int argumentCount, Func<int, int> argFieldCount)
    {
        var argumentFieldCounts = new int[argumentCount];
        for (var i = 0; i < argumentCount; i++)
            argumentFieldCounts[i] = argFieldCount(i);
        StructFieldAccess.ComputeFlatArgumentLayout(argumentFieldCounts, out var flatStart, out _);
        return flatStart;
    }

    internal static int FlatArgumentTotal(int[] flatArgLayout, Func<int, int> argFieldCount)
    {
        return flatArgLayout.Length == 0
            ? 0
            : flatArgLayout[^1] + argFieldCount(flatArgLayout.Length - 1);
    }

    internal static int ArrayElementCells(ITypeDefOrRef elementType,
        Func<TypeDefinition, StructShape> structShapeOfType)
    {
        if (elementType is TypeDefinition { IsValueType: true } shaped)
            return structShapeOfType(shaped).Size;

        return IsOneCellArrayElement(elementType, structShapeOfType) ? 1 : 0;
    }

    internal static bool IsOneCellArrayElement(ITypeDefOrRef elementType,
        Func<TypeDefinition, StructShape> structShapeOfType)
    {
        return elementType switch
        {
            TypeDefinition { IsValueType: false } => true,
            TypeDefinition { IsValueType: true } valueTypeDef => structShapeOfType(valueTypeDef).Size == 1,
            TypeReference reference => ReflectionSiteLowering.IsOneCellArrayElementType(reference),
            // A constructed generic class or an array is a reference of one cell. The lookup below only knows scalar
            // names.
            TypeSpecification { Signature: GenericInstanceTypeSignature { IsValueType: false } } => true,
            TypeSpecification { Signature: SzArrayTypeSignature or ArrayTypeSignature } => true,
            _ => CorLibScalars.Of(elementType) is not null
        };
    }
}
