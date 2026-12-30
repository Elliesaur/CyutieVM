using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Compile.Injection.Extensions;

namespace CyutieVM.Core.Compile.Shaping.Engine;

/// <summary>Folds the injected copy's types into one wherever nothing dispatches through them.</summary>
internal sealed class RuntimeTypeMerger : IProtectionStage
{
    public string Name => "type merger";

    public IReadOnlyList<TypeDefinition> Run(IReadOnlyList<TypeDefinition> injected, RuntimeShaping shaping)
    {
        return Merge(injected, shaping.RootTypes);
    }

    public static IReadOnlyList<TypeDefinition> Merge(
        IReadOnlyList<TypeDefinition> injected, IReadOnlyList<TypeDefinition> roots)
    {
        var kept = new HashSet<TypeDefinition>(roots, ReferenceEqualityComparer.Instance);

        var all = injected.SelfAndNested().ToList();
        var observed = ObservedTypes(all);

        // A type with derived types stays. The image builder refuses a base row that was folded away.
        foreach (var type in all)
            if (type.BaseType as TypeDefinition is { } based)
                kept.Add(based);

        var foldable = all.Where(type => IsFoldable(type, observed) && !kept.Contains(type)).ToList();
        if (foldable.Count < 2) return injected;

        var holder = foldable[0];
        var taken = new HashSet<string>(
            holder.Methods.Select(Key).Concat(holder.Fields.Select(f => f.Name?.ToString() ?? string.Empty)),
            StringComparer.Ordinal);

        List<TypeDefinition> gone = [];
        foreach (var folded in foldable.Skip(1))
        {
            // A constructor cannot be renamed. A type whose constructor collides with one of the holder is left alone.
            if (folded.Methods.Any(m => m.IsConstructor && !m.IsStatic && taken.Contains(Key(m))))
                continue;

            foreach (var method in folded.Methods.ToArray())
            {
                folded.Methods.Remove(method);
                if (!taken.Add(Key(method)))
                    method.Name = Free(taken, candidate => $"{candidate}|{method.Signature}");
                holder.Methods.Add(method);
            }

            foreach (var field in folded.Fields.ToArray())
            {
                folded.Fields.Remove(field);
                if (!taken.Add(field.Name?.ToString() ?? string.Empty))
                    field.Name = Free(taken, candidate => candidate);
                holder.Fields.Add(field);
            }

            // A cached delegate's holder is nested in the type that creates it and the creating method has just moved.
            // Re-parenting keeps the two together.
            foreach (var nested in folded.NestedTypes.ToArray())
            {
                folded.NestedTypes.Remove(nested);
                holder.NestedTypes.Add(nested);
            }

            if (folded.DeclaringType is { } parent)
                parent.NestedTypes.Remove(folded);
            else
                folded.DeclaringModule?.TopLevelTypes.Remove(folded);
            gone.Add(folded);
        }

        // A static class is abstract and sealed. A holder with an instance constructor gets built and loses the
        // abstract flag.
        if (holder.Methods.Any(m => m is { IsConstructor: true, IsStatic: false }))
            holder.Attributes &= ~TypeAttributes.Abstract;

        // Signatures that name a folded type are changed to the holder. References to its members still resolve but the
        // type row is gone.
        Rename(all, gone, holder);

        var removed = new HashSet<TypeDefinition>(gone, ReferenceEqualityComparer.Instance);
        return [.. injected.Where(t => !removed.Contains(t))];
    }

    private static void Rename(
        IReadOnlyList<TypeDefinition> all, IReadOnlyList<TypeDefinition> gone, TypeDefinition holder)
    {
        if (gone.Count == 0) return;

        var folded = new HashSet<TypeDefinition>(gone, ReferenceEqualityComparer.Instance);
        var target = holder.ToTypeSignature();

        TypeSignature Swap(TypeSignature type)
        {
            switch (type)
            {
                case TypeDefOrRefSignature { Type: TypeDefinition named } when folded.Contains(named):
                    return target;
                case ByReferenceTypeSignature byRef:
                    return Swap(byRef.BaseType).MakeByReferenceType();
                case SzArrayTypeSignature array:
                    return Swap(array.BaseType).MakeSzArrayType();
                case GenericInstanceTypeSignature generic:
                    return generic.GenericType.MakeGenericInstanceType(
                        generic.IsValueType, [.. generic.TypeArguments.Select(Swap)]);
                default:
                    return type;
            }
        }

        foreach (var type in all)
        {
            foreach (var field in type.Fields)
                if (field.Signature is { } signature)
                    field.Signature = new FieldSignature(signature.Attributes, Swap(signature.FieldType));

            foreach (var method in type.Methods)
            {
                if (method.Signature is { } signature)
                    method.Signature = new MethodSignature(
                        signature.Attributes,
                        Swap(signature.ReturnType),
                        signature.ParameterTypes.Select(Swap))
                    {
                        GenericParameterCount = signature.GenericParameterCount
                    };

                if (method.CilMethodBody is not { } body) continue;
                foreach (var local in body.LocalVariables)
                    local.VariableType = Swap(local.VariableType);
                foreach (var instruction in body.Instructions)
                    if (instruction.Operand is TypeDefinition definition && folded.Contains(definition))
                        instruction.Operand = holder;
            }
        }
    }

    private static bool IsFoldable(TypeDefinition type, IReadOnlySet<ITypeDescriptor> observed)
    {
        if (type.IsInterface || type.IsValueType || type.IsEnum) return false;
        if (type.NestedTypes.Any(nested => !IsCompilerGenerated(nested))) return false;
        if (type.Interfaces.Count > 0) return false;
        if (type.BaseType?.IsTypeOf("System", "Object") != true) return false;
        if (type.Methods.Any(method => method.IsVirtual)) return false;
        if (type.GetStaticConstructor() is not null) return false;

        // A type that is cast to, tested, boxed or tokenized has observable identity. Merging it would change results.
        // Types in generic instantiations are excluded because AsmResolver cannot rewrite them.
        return !observed.Contains(type);
    }

    private static IReadOnlySet<ITypeDescriptor> ObservedTypes(IReadOnlyList<TypeDefinition> all)
    {
        var observed = new HashSet<ITypeDescriptor>(SignatureComparer.Default);

        void Generic(TypeSignature? type)
        {
            switch (type)
            {
                case GenericInstanceTypeSignature instance:
                    foreach (var argument in instance.TypeArguments)
                        Everything(argument);
                    break;
                case TypeSpecificationSignature wrapper:
                    Generic(wrapper.BaseType);
                    break;
            }
        }

        void Everything(TypeSignature? type)
        {
            if (type is not null) observed.Add(type);
            if (type is TypeSpecificationSignature wrapper) Everything(wrapper.BaseType);
            if (type is GenericInstanceTypeSignature instance)
                foreach (var argument in instance.TypeArguments)
                    Everything(argument);
        }

        foreach (var type in all)
        {
            foreach (var field in type.Fields)
                Generic(field.Signature?.FieldType);

            foreach (var method in type.Methods)
            {
                if (method.Signature is { } signature)
                {
                    Generic(signature.ReturnType);
                    foreach (var parameter in signature.ParameterTypes) Generic(parameter);
                }

                if (method.CilMethodBody is not { } body) continue;
                foreach (var local in body.LocalVariables) Generic(local.VariableType);
                foreach (var instruction in body.Instructions)
                {
                    if (instruction.OpCode.Code
                            is CilCode.Castclass or CilCode.Isinst or CilCode.Ldtoken or CilCode.Box
                        && instruction.Operand is ITypeDefOrRef named)
                        observed.Add(named);

                    switch (instruction.Operand)
                    {
                        case MemberReference { DeclaringType: TypeSpecification { Signature: { } owner } }:
                            Everything(owner);
                            break;
                        case MethodSpecification { Signature: { } specialized }:
                            foreach (var argument in specialized.TypeArguments) Everything(argument);
                            break;
                    }
                }
            }
        }

        return observed;
    }

    private static bool IsCompilerGenerated(TypeDefinition type)
    {
        return type.Name?.ToString() is { Length: > 0 } name && name[0] == '<';
    }

    private static string Free(ISet<string> taken, Func<string, string> keyOf)
    {
        for (var ordinal = 0;; ordinal++)
        {
            var candidate = $"m{ordinal:x}";
            if (taken.Add(keyOf(candidate)))
                return candidate;
        }
    }

    private static string Key(MethodDefinition method)
    {
        return $"{method.Name}|{method.Signature}";
    }
}
