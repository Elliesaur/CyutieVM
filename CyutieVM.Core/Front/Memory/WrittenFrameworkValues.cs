using System.Runtime.CompilerServices;
using AsmResolver.DotNet;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Compile.Calls;

namespace CyutieVM.Core.Front.Memory;

/// <summary>Finds the framework value fields that some method of a module writes in place.</summary>
internal static class WrittenFrameworkValues
{
    private static readonly ConditionalWeakTable<ModuleDefinition, IReadOnlySet<FieldDefinition>> Read = new();

    public static IReadOnlySet<FieldDefinition> Of(ModuleDefinition module)
    {
        return Read.GetValue(module, Reading);
    }

    public static bool IsWritten(ModuleDefinition? module, IFieldDescriptor? field)
    {
        return module is not null && field is not null
                                  && SameModuleField(field) is { } defined
                                  && Of(module).Contains(defined);
    }

    private static IReadOnlySet<FieldDefinition> Reading(ModuleDefinition module)
    {
        HashSet<FieldDefinition> written = new(ReferenceEqualityComparer.Instance);
        foreach (var type in module.GetAllTypes())
        foreach (var method in type.Methods)
        {
            if (method.CilMethodBody is not { } body) continue;

            var instructions = body.Instructions;
            for (var at = 0; at < instructions.Count; at++)
            {
                if (instructions[at].OpCode.Code != CilCode.Ldflda) continue;
                if (instructions[at].Operand is not IFieldDescriptor named) continue;
                if (SameModuleField(named) is not { IsStatic: false } field) continue;
                if (field.Signature?.FieldType is not { } held || !HostValueLocals.IsHostSlotType(held)) continue;
                if (AsyncBuilderMarshal.IsBuilder(held.ToTypeDefOrRef())) continue;
                if (at + 1 < instructions.Count && instructions[at + 1].OpCode.Code == CilCode.Initobj) continue;

                written.Add(field);
            }
        }

        return written;
    }

    private static FieldDefinition? SameModuleField(IFieldDescriptor field)
    {
        return field switch
        {
            FieldDefinition defined => defined,
            MemberReference { Parent: TypeDefinition owner } reference =>
                owner.Fields.FirstOrDefault(one => one.Name == reference.Name),
            _ => null
        };
    }
}
