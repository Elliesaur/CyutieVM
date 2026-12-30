using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using AsmResolver;
using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using TypeAttributes = AsmResolver.PE.DotNet.Metadata.Tables.TypeAttributes;

namespace CyutieVM.Core;

public sealed partial class WholeProgramCompiler
{
    private static FieldDefinition EmitPayload(
        ModuleDefinition module, TypeDefinition stubType, CilInstructionCollection il, byte[] blob,
        (string Namespace, string StubType, string StubMethod) shape, string mark)
    {
        var holder = new TypeDefinition(null, shape.Namespace + shape.StubType + mark,
            TypeAttributes.NestedPrivate | TypeAttributes.Sealed | TypeAttributes.ExplicitLayout,
            module.DefaultImporter.ImportType(typeof(ValueType)));
        holder.ClassLayout = new ClassLayout(1, (uint)blob.Length);
        stubType.NestedTypes.Add(holder);

        var data = new FieldDefinition(shape.StubMethod + shape.StubType + mark,
            FieldAttributes.Assembly
            | FieldAttributes.Static
            | FieldAttributes.InitOnly,
            new FieldSignature(holder.ToTypeSignature()));
        data.FieldRva = new DataSegment(blob);
        data.HasFieldRva = true;
        stubType.Fields.Add(data);

        LoadPayload(module, il, data, blob.Length);

        return data;
    }

    private static void LoadPayload(
        ModuleDefinition module, CilInstructionCollection il, FieldDefinition data, int length)
    {
        il.Add(CilOpCodes.Ldc_I4, length);
        il.Add(CilOpCodes.Newarr, module.CorLibTypeFactory.Byte.Type);
        il.Add(CilOpCodes.Dup);
        il.Add(CilOpCodes.Ldtoken, data);
        il.Add(CilOpCodes.Call, module.DefaultImporter.ImportMethod(
            typeof(RuntimeHelpers).GetMethod(nameof(RuntimeHelpers.InitializeArray),
                [typeof(Array), typeof(RuntimeFieldHandle)])!));
    }

    /// <summary>Chooses three values and a shape that combine into the mask of a payload.</summary>
    internal static (ulong First, ulong Second, ulong Third, int Shape) InstrumentationParts(
        KeySchedule keys, long mask)
    {
        var chosen = keys.Subkey("instrumentation-parts/v1", 17);
        var first = BinaryPrimitives.ReadUInt64LittleEndian(chosen);
        var second = BinaryPrimitives.ReadUInt64LittleEndian(chosen.AsSpan(8));
        var word = unchecked((ulong)mask);
        var shape = chosen[16] & 3;

        var third = shape switch
        {
            0 => unchecked(word - (first ^ second)),
            1 => unchecked((first + second) ^ word),
            2 => unchecked((first - second) ^ word),
            _ => unchecked((first ^ second) - word)
        };

        return (first, second, third, shape);
    }

    internal static CilOpCode Joins(int shape)
    {
        return shape switch
        {
            1 => CilOpCodes.Add,
            2 => CilOpCodes.Sub,
            _ => CilOpCodes.Xor
        };
    }

    /// <summary>What joins the third word of a chosen shape to the first two.</summary>
    internal static CilOpCode Closes(int shape)
    {
        return shape switch
        {
            0 => CilOpCodes.Add,
            3 => CilOpCodes.Sub,
            _ => CilOpCodes.Xor
        };
    }
}
