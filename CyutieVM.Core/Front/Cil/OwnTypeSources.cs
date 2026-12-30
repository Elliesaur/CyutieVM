using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Cil.Patterns;
using CyutieVM.Core.Front.Reflection;

namespace CyutieVM.Core.Front.Cil;

/// <summary>Finds the methods and fields that can only yield a <c>typeof</c> of a module type.</summary>
internal sealed class OwnTypeSources
{
    private readonly Dictionary<IMemberDescriptor, List<TypeDefinition>> _sources =
        new(ReferenceEqualityComparer.Instance);

    public OwnTypeSources(ModuleDefinition module)
    {
        Dictionary<FieldDefinition, List<TypeDefinition>> fields = new(ReferenceEqualityComparer.Instance);
        HashSet<FieldDefinition> mixed = new(ReferenceEqualityComparer.Instance);
        var library = module.ManagedEntryPointMethod is null;
        foreach (var type in module.GetAllTypes())
        foreach (var method in type.Methods)
        {
            if (method.CilMethodBody is not { } body) continue;

            if (IsType(method.Signature?.ReturnType) && !(method.IsVirtual && !method.IsFinal)
                                                      && Returned(body) is { } returned)
                _sources[method] = returned;

            Stored(body, fields, mixed);
        }

        foreach (var (field, types) in fields)
            if (!mixed.Contains(field) && !(library && IsVisible(field)))
                _sources[field] = types;
    }

    /// <summary>
    ///     Returns the types a call or field load can yield a <c>typeof</c> of. The result is <c>null</c> if it may
    ///     yield something else.
    /// </summary>
    public IReadOnlyList<TypeDefinition>? TypesOf(CilInstruction producer)
    {
        return producer is
               {
                   OpCode.Code: CilCode.Call or CilCode.Ldfld or CilCode.Ldsfld, Operand: IMemberDescriptor member
               }
               && _sources.TryGetValue(member, out var types)
            ? types
            : null;
    }

    private static bool IsVisible(FieldDefinition field)
    {
        return field.IsPublic || field.IsFamily || field.IsFamilyOrAssembly;
    }

    private static bool IsType(TypeSignature? type)
    {
        return type?.IsTypeOf("System", "Type") == true;
    }

    private static List<TypeDefinition>? Returned(CilMethodBody body)
    {
        var view = LiftedBody.Of(body);
        List<TypeDefinition> types = [];
        foreach (var ret in body.Instructions.Where(instruction => instruction.OpCode.Code == CilCode.Ret))
        {
            if (ReflectionSiteLowering.OwnTypeof(view, ret, 0) is not var (type, _)) return null;

            if (!types.Contains(type)) types.Add(type);
        }

        return types.Count > 0 ? types : null;
    }

    private static void Stored(CilMethodBody body, Dictionary<FieldDefinition, List<TypeDefinition>> fields,
        HashSet<FieldDefinition> mixed)
    {
        LiftedBody? view = null;
        foreach (var instruction in body.Instructions)
        {
            if (instruction.Operand is not FieldDefinition field || !IsType(field.Signature?.FieldType)) continue;

            switch (instruction.OpCode.Code)
            {
                case CilCode.Ldflda or CilCode.Ldsflda:
                    mixed.Add(field);
                    break;

                case CilCode.Stfld or CilCode.Stsfld:
                    view ??= LiftedBody.Of(body);
                    if (ReflectionSiteLowering.OwnTypeof(view, instruction, 0) is var (type, _))
                    {
                        var types = fields.TryGetValue(field, out var known) ? known : fields[field] = [];
                        if (!types.Contains(type)) types.Add(type);
                    }
                    else
                    {
                        mixed.Add(field);
                    }

                    break;
            }
        }
    }
}
