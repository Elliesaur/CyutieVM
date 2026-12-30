using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using CyutieVM.Core.Front.Rewriting;

namespace CyutieVM.Core.Front.Cil;

/// <summary>Gives a volatile field its plain type. Each access to it already has a volatile prefix.</summary>
internal sealed class VolatileFieldRewrite : IInputRewrite
{
    public void Apply(RewriteContext context)
    {
        var module = context.Module;
        HashSet<FieldDefinition> plain = new(ReferenceEqualityComparer.Instance);
        foreach (var field in module.GetAllTypes().SelectMany(type => type.Fields))
        {
            // Other assemblies refer to a visible field by its whole signature.
            if (context.IsLibrary && (field.IsFamily || field.IsFamilyOrAssembly || field.IsPublic)) continue;

            if (field.Signature is { } signature && TryPlain(signature)) plain.Add(field);
        }

        if (plain.Count == 0) return;

        foreach (var method in module.GetAllTypes().SelectMany(type => type.Methods))
        {
            if (method.CilMethodBody is not { } body) continue;

            foreach (var instruction in body.Instructions)
            {
                if (instruction.Operand is not MemberReference { Signature: FieldSignature signature } reference)
                    continue;

                ((IFieldDescriptor)reference).Resolve(module.RuntimeContext, out var field);
                if (field is not null && plain.Contains(field)) TryPlain(signature);
            }
        }
    }

    private static bool TryPlain(FieldSignature signature)
    {
        if (signature.FieldType is not CustomModifierTypeSignature modified
            || !modified.ModifierType.IsTypeOf("System.Runtime.CompilerServices", "IsVolatile"))
            return false;

        signature.FieldType = modified.BaseType;

        return true;
    }
}
