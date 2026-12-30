using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using AsmResolver;
using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;

namespace CyutieVM.Core.Generate.Emit.Keys;

/// <summary>Declares fields whose data the image writer fills and reaches that data by handle.</summary>
internal static class DataRecord
{
    /// <summary>Declares a field of the given size with a type of its own.</summary>
    public static FieldDefinition Declare(IlTarget target, int size)
    {
        var owner = target.Holder;
        var module = owner.DeclaringModule
                     ?? throw new EmissionException("This engine's holder belongs to no module.");

        var layout = new TypeDefinition(
            null,
            target.NextName(),
            TypeAttributes.NestedPrivate | TypeAttributes.Sealed | TypeAttributes.ExplicitLayout,
            module.DefaultImporter.ImportType(typeof(ValueType)))
        {
            ClassLayout = new ClassLayout(1, (uint)size)
        };
        owner.NestedTypes.Add(layout);

        var field = new FieldDefinition(
            target.NextName(), EngineAccess.Field, new FieldSignature(layout.ToTypeSignature()))
        {
            FieldRva = new DataSegment(new byte[size]),
            HasFieldRva = true
        };
        owner.Fields.Add(field);

        return field;
    }

    /// <summary>Lists the instructions that leave the data of a field as an array of wide numbers.</summary>
    public static IReadOnlyList<CilInstruction> Array(FieldDefinition field)
    {
        var module = field.DeclaringModule!;

        return
        [
            new CilInstruction(CilOpCodes.Ldc_I4, (int)field.FieldRva!.GetPhysicalSize() / sizeof(long)),
            new CilInstruction(CilOpCodes.Newarr, module.CorLibTypeFactory.Int64.ToTypeDefOrRef()),
            new CilInstruction(CilOpCodes.Dup),
            new CilInstruction(CilOpCodes.Ldtoken, field),
            new CilInstruction(CilOpCodes.Call, module.DefaultImporter.ImportMethod(
                typeof(RuntimeHelpers).GetMethod(
                    nameof(RuntimeHelpers.InitializeArray), [typeof(Array), typeof(RuntimeFieldHandle)])!))
        ];
    }

    /// <summary>Lists the instructions that take the address of a field's data by its handle.</summary>
    public static IReadOnlyList<CilInstruction> Address(FieldDefinition field)
    {
        var importer = field.DeclaringModule!.DefaultImporter;
        var spans = typeof(RuntimeHelpers).GetMethod(nameof(RuntimeHelpers.CreateSpan))!;
        var refers = typeof(MemoryMarshal).GetMethods().Single(method =>
            method.Name == nameof(MemoryMarshal.GetReference)
            && method.GetParameters()[0].ParameterType.GetGenericTypeDefinition() == typeof(ReadOnlySpan<>));

        return
        [
            new CilInstruction(CilOpCodes.Ldtoken, field),
            new CilInstruction(CilOpCodes.Call, importer.ImportMethod(spans.MakeGenericMethod(typeof(byte)))),
            new CilInstruction(CilOpCodes.Call, importer.ImportMethod(refers.MakeGenericMethod(typeof(byte)))),
            new CilInstruction(CilOpCodes.Conv_U8)
        ];
    }
}
