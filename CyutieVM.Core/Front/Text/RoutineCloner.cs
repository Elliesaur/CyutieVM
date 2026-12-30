using AsmResolver.DotNet;
using AsmResolver.DotNet.Cloning;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Metadata.Tables;

namespace CyutieVM.Core.Front.Text;

internal static class RoutineCloner
{
    /// <summary>
    ///     Adds the wanted methods of a template and everything of it they reach. Returns the type with them.
    /// </summary>
    public static TypeDefinition Add(
        ModuleDefinition module, string name, Type template, IReadOnlySet<string> wanted)
    {
        var source = ModuleDefinition.FromFile(template.Assembly.Location);
        var written = source.GetAllTypes().First(one => one.Name == template.Name);
        var (methods, types) = Reached(written, written.Methods.Where(one =>
            one.CilMethodBody is not null && wanted.Contains(one.Name?.ToString() ?? string.Empty)));
        var cloner = new MemberCloner(module).Include(methods);
        foreach (var type in types) cloner.Include(type, true);
        var result = cloner.Clone();

        var host = new TypeDefinition(
            null,
            name,
            TypeAttributes.NotPublic | TypeAttributes.Abstract | TypeAttributes.Sealed,
            module.CorLibTypeFactory.Object.Type);
        module.TopLevelTypes.Add(host);

        foreach (var method in methods) host.Methods.Add((MethodDefinition)result.GetClonedMember(method));
        foreach (var type in types) host.NestedTypes.Add((TypeDefinition)result.GetClonedMember(type));

        // A cloned method typed its `this` before it had a declaring type.
        foreach (var method in Within(host).SelectMany(type => type.Methods))
            method.Parameters.PullUpdatesFromMethodSignature();

        return host;
    }

    public static MethodDefinition FindMethod(TypeDefinition host, string name)
    {
        return host.Methods.First(one => one.Name == name);
    }

    /// <summary>
    ///     Returns the holder's methods and nested types that the routines reach. Nested types are taken whole.
    /// </summary>
    public static (IReadOnlyList<MethodDefinition> Methods, IReadOnlyList<TypeDefinition> Types) Reached(
        TypeDefinition holder, IEnumerable<MethodDefinition> routines)
    {
        HashSet<MethodDefinition> methods = new(ReferenceEqualityComparer.Instance);
        HashSet<TypeDefinition> types = new(ReferenceEqualityComparer.Instance);
        Queue<MethodDefinition> pending = new(routines);
        while (pending.TryDequeue(out var method))
        {
            if (!methods.Add(method) || method.CilMethodBody is not { } body) continue;

            foreach (var operand in body.Instructions.Select(instruction => instruction.Operand))
            {
                if (operand is MethodDefinition { DeclaringType: var owner } called && ReferenceEquals(owner, holder))
                    pending.Enqueue(called);
                else if (operand is MethodSpecification { Method: MethodDefinition generic }
                         && ReferenceEquals(generic.DeclaringType, holder))
                    pending.Enqueue(generic);
                else if (NestedIn(holder, operand) is { } nested && types.Add(nested))
                    foreach (var inner in nested.Methods)
                        pending.Enqueue(inner);
            }
        }

        methods.RemoveWhere(method => !ReferenceEquals(method.DeclaringType, holder));

        return ([.. holder.Methods.Where(methods.Contains)], [.. holder.NestedTypes.Where(types.Contains)]);
    }

    private static IEnumerable<TypeDefinition> Within(TypeDefinition type)
    {
        return type.NestedTypes.SelectMany(Within).Prepend(type);
    }

    private static TypeDefinition? NestedIn(TypeDefinition holder, object? operand)
    {
        var named = operand switch
        {
            IMemberDescriptor { DeclaringType: { } owner } when operand is not ITypeDescriptor => owner,
            ITypeDescriptor type => type,
            _ => null
        };
        var definition = named switch
        {
            TypeDefinition plain => plain,
            TypeSpecification { Signature: GenericInstanceTypeSignature { GenericType: TypeDefinition generic } } =>
                generic,
            _ => null
        };

        while (definition?.DeclaringType is { } outer && !ReferenceEquals(outer, holder)) definition = outer;

        return definition is not null && ReferenceEquals(definition.DeclaringType, holder) ? definition : null;
    }
}
