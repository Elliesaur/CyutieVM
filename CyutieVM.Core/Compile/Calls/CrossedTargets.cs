using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using FieldAttributes = AsmResolver.PE.DotNet.Metadata.Tables.FieldAttributes;
using MethodAttributes = AsmResolver.PE.DotNet.Metadata.Tables.MethodAttributes;
using TypeAttributes = AsmResolver.PE.DotNet.Metadata.Tables.TypeAttributes;

namespace CyutieVM.Core.Compile.Calls;

/// <summary>Makes the module's members and types that a host call uses accessible to its caller.</summary>
internal static class CrossedTargets
{
    public static void Raise(IReadOnlyList<ExternalCallInfo> calls)
    {
        foreach (var call in calls) Raise(call.Descriptor);
    }

    public static void Raise(IMethodDescriptor? member)
    {
        // The engine's types refer to every type argument of a call and need access to each one.
        RaiseArguments(member);

        // A definition always belongs to this module. Framework methods arrive as references.
        if (DefinitionOf(member) is not { } declared) return;

        if (WholeProgramCompiler.ReachableFromThisAssembly(declared)) return;

        // Accessibility is only raised to keep public members public.
        declared.Attributes =
            (declared.Attributes & ~MethodAttributes.MemberAccessMask) | MethodAttributes.Assembly;
    }

    /// <summary>
    ///     Raises every member that a body uses without access to it. A rewrite may call an implementation directly
    ///     where the program called an interface and the runtime checks that access.
    /// </summary>
    public static void RaiseNamed(ModuleDefinition module)
    {
        foreach (var type in module.GetAllTypes())
        foreach (var method in type.Methods)
        foreach (var instruction in method.CilMethodBody?.Instructions ?? Enumerable.Empty<CilInstruction>())
            switch (instruction.Operand)
            {
                case FieldDefinition { IsPrivate: true } field when !IsInside(type, field.DeclaringType):
                    field.Attributes = (field.Attributes & ~FieldAttributes.FieldAccessMask) | FieldAttributes.Assembly;
                    RaiseType(field.DeclaringType!);

                    break;
                case IMethodDescriptor member when DefinitionOf(member) is { IsPrivate: true } target
                                                   && !IsInside(type, target.DeclaringType):
                    Raise(target);
                    RaiseType(target.DeclaringType!);

                    break;
            }
    }

    public static void RaiseArguments(IMethodDescriptor? member)
    {
        foreach (var named in InstantiatedOver(member)) RaiseType(named);
    }

    // A type can access the private members of itself and of its enclosing types.
    private static bool IsInside(TypeDefinition type, TypeDefinition? owner)
    {
        for (var level = type; level is not null; level = level.DeclaringType)
            if (level == owner)
                return true;

        return false;
    }

    // Access to a nested type goes through every enclosing type and each level is raised.
    private static void RaiseType(TypeDefinition type)
    {
        for (var level = type; level is { IsNested: true }; level = level.DeclaringType)
            if (level.IsNestedPrivate || level.IsNestedFamily || level.IsNestedFamilyAndAssembly)
                level.Attributes = (level.Attributes & ~TypeAttributes.VisibilityMask) | TypeAttributes.NestedAssembly;
    }

    private static IEnumerable<TypeDefinition> InstantiatedOver(IMethodDescriptor? member)
    {
        IEnumerable<TypeSignature> arguments = member switch
        {
            MethodSpecification { Signature: { } instance } specification =>
                instance.TypeArguments.Concat(DeclaringArguments(specification.DeclaringType)),
            _ => DeclaringArguments(member?.DeclaringType)
        };

        return arguments.SelectMany(Mentioned);
    }

    private static IEnumerable<TypeSignature> DeclaringArguments(ITypeDescriptor? declaring)
    {
        return declaring is TypeSpecification { Signature: GenericInstanceTypeSignature instance }
            ? instance.TypeArguments
            : [];
    }

    private static IEnumerable<TypeDefinition> Mentioned(TypeSignature type)
    {
        switch (type)
        {
            case TypeDefOrRefSignature { Type: TypeDefinition defined }:
                yield return defined;

                break;
            case GenericInstanceTypeSignature instance:
                if (instance.GenericType is TypeDefinition open) yield return open;
                foreach (var argument in instance.TypeArguments)
                foreach (var inner in Mentioned(argument))
                    yield return inner;

                break;
            case TypeSpecificationSignature wrapped:
                foreach (var inner in Mentioned(wrapped.BaseType)) yield return inner;

                break;
        }
    }

    private static MethodDefinition? DefinitionOf(IMethodDescriptor? member)
    {
        return member switch
        {
            MethodDefinition declared => declared,
            MethodSpecification { Method: MethodDefinition declared } => declared,
            _ => null
        };
    }
}
