using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using CyutieVM.Core.Compile.Injection.Extensions;
using CyutieVM.Core.Compile.Shaping.Engine;

namespace CyutieVM.Core.Generate.Emit.Host;

/// <summary>Removes members of the kept types cloned into the module that nothing calls.</summary>
internal static class CloneSweep
{
    /// <summary>Removes every uncalled method, unread static field and unneeded type. Returns the types left.</summary>
    public static IReadOnlyList<TypeDefinition> Prune(
        ModuleDefinition module, IReadOnlyList<TypeDefinition> landed, IReadOnlyList<MethodDefinition> stated)
    {
        var owned = new HashSet<TypeDefinition>(landed.SelfAndNested(), ReferenceEqualityComparer.Instance);
        var roots = new HashSet<MethodDefinition>(stated, ReferenceEqualityComparer.Instance);
        var named = new HashSet<TypeDefinition>(ReferenceEqualityComparer.Instance);

        foreach (var type in module.GetAllTypes().Where(type => !owned.Contains(type)))
            Calling(type, owned, roots, named);

        var surviving = InjectedReachability.Prune(landed, [.. roots], [.. named]);

        // A field read only by removed bodies is an unused table. The second walk drops the types that only such fields
        // referred to.
        var read = Read(module);
        foreach (var type in surviving.SelfAndNested())
            foreach (var field in type.Fields.Where(field => field.IsStatic && !field.IsLiteral && !read.Contains(field))
                         .ToArray())
                type.Fields.Remove(field);

        return InjectedReachability.Prune(surviving, [.. roots], [.. named]);
    }

    private static HashSet<FieldDefinition> Read(ModuleDefinition module)
    {
        var read = new HashSet<FieldDefinition>(ReferenceEqualityComparer.Instance);
        foreach (var type in module.GetAllTypes())
        foreach (var method in type.Methods)
        {
            if (method.CilMethodBody is not { } body) continue;

            foreach (var instruction in body.Instructions)
                if (instruction.Operand is FieldDefinition field)
                    read.Add(field);
        }

        return read;
    }

    private static void Calling(
        TypeDefinition type, HashSet<TypeDefinition> owned, HashSet<MethodDefinition> roots, HashSet<TypeDefinition> named)
    {
        foreach (var field in type.Fields) Name(field.Signature?.FieldType, owned, named);

        foreach (var method in type.Methods)
        {
            if (method.Signature is { } signature)
            {
                Name(signature.ReturnType, owned, named);
                foreach (var parameter in signature.ParameterTypes) Name(parameter, owned, named);
            }

            if (method.CilMethodBody is not { } body) continue;

            foreach (var local in body.LocalVariables) Name(local.VariableType, owned, named);
            foreach (var handler in body.ExceptionHandlers) Name(handler.ExceptionType, owned, named);

            foreach (var instruction in body.Instructions)
                switch (instruction.Operand)
                {
                    case MethodDefinition called:
                        Call(called, owned, roots, named);
                        break;
                    case MethodSpecification { Method: MethodDefinition generic }:
                        Call(generic, owned, roots, named);
                        break;
                    case FieldDefinition field:
                        Name(field.DeclaringType, owned, named);
                        break;
                    case ITypeDefOrRef mentioned:
                        Name(mentioned, owned, named);
                        break;
                }
        }
    }

    private static void Call(
        MethodDefinition called, HashSet<TypeDefinition> owned, HashSet<MethodDefinition> roots, HashSet<TypeDefinition> named)
    {
        if (called.DeclaringType is not { } declaring || !owned.Contains(declaring)) return;

        roots.Add(called);
        Name(declaring, owned, named);
    }

    private static void Name(ITypeDefOrRef? type, HashSet<TypeDefinition> owned, HashSet<TypeDefinition> named)
    {
        switch (type)
        {
            case TypeDefinition definition when owned.Contains(definition):
                for (var around = definition; around is not null; around = around.DeclaringType)
                    named.Add(around);
                break;
            case TypeSpecification { Signature: { } signature }:
                Name(signature, owned, named);
                break;
        }
    }

    private static void Name(TypeSignature? signature, HashSet<TypeDefinition> owned, HashSet<TypeDefinition> named)
    {
        switch (signature)
        {
            case TypeDefOrRefSignature plain:
                Name(plain.Type, owned, named);
                break;
            case GenericInstanceTypeSignature generic:
                Name(generic.GenericType, owned, named);
                foreach (var argument in generic.TypeArguments) Name(argument, owned, named);
                break;
            case TypeSpecificationSignature wrapper:
                Name(wrapper.BaseType, owned, named);
                break;
        }
    }
}
