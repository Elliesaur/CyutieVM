using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;

namespace CyutieVM.Core.Generate.Emit.Keys;

/// <summary>
///     Writes the method that finds where the metadata and the resources of the loaded image end. A reading of a
///     shortened image then yields a wrong number and no fault.
/// </summary>
internal static class ImageLimit
{
    private const int HeaderBytes = 72;

    // The header has an address and a size at each. Both are zero if the image has no resources.
    private const int MetadataAt = 8;

    private const int ResourcesAt = 24;

    /// <summary>Declares the method that returns the first address past the metadata and the resources.</summary>
    public static MethodDefinition Declare(IlTarget target, FieldDefinition slots, int headerAt, int headerRvaAt)
    {
        var owner = target.Holder;
        var corlib = owner.DeclaringModule!.CorLibTypeFactory;
        var at = new CilLocalVariable(corlib.Int64);
        var header = new CilLocalVariable(corlib.Int64);
        var end = new CilLocalVariable(corlib.Int64);
        var resources = new CilLocalVariable(corlib.Int64);
        var body = new CilMethodBody { InitializeLocals = true };
        body.LocalVariables.Add(at);
        body.LocalVariables.Add(header);
        body.LocalVariables.Add(end);
        body.LocalVariables.Add(resources);

        var il = body.Instructions;
        il.Add(CilOpCodes.Ldsflda, slots);
        il.Add(CilOpCodes.Conv_U8);
        il.Add(CilOpCodes.Stloc, at);
        il.Add(CilOpCodes.Ldloc, at);
        Read(il, at, headerAt, CilOpCodes.Ldind_I8);
        il.Add(CilOpCodes.Add);
        il.Add(CilOpCodes.Stloc, header);

        // If the header was moved no range fits and every reading is wrong.
        var states = new CilInstruction(CilOpCodes.Nop);
        Read(il, header, 0, CilOpCodes.Ldind_U4);
        il.Add(CilOpCodes.Ldc_I8, (long)HeaderBytes);
        il.Add(CilOpCodes.Beq, new CilInstructionLabel(states));
        il.Add(CilOpCodes.Ldloc, at);
        il.Add(CilOpCodes.Ret);

        il.Add(states);
        ReadEnd(il, header, MetadataAt, end);
        ReadEnd(il, header, ResourcesAt, resources);
        var found = new CilInstruction(CilOpCodes.Nop);
        il.Add(CilOpCodes.Ldloc, end);
        il.Add(CilOpCodes.Ldloc, resources);
        il.Add(CilOpCodes.Bge_Un, new CilInstructionLabel(found));
        il.Add(CilOpCodes.Ldloc, resources);
        il.Add(CilOpCodes.Stloc, end);

        // It all lies in one section. The distance is the same however the runtime maps the file.
        il.Add(found);
        il.Add(CilOpCodes.Ldloc, header);
        il.Add(CilOpCodes.Ldloc, end);
        il.Add(CilOpCodes.Add);
        Read(il, at, headerRvaAt, CilOpCodes.Ldind_I8);
        il.Add(CilOpCodes.Sub);
        il.Add(CilOpCodes.Ret);

        var method = new MethodDefinition(
            target.NextName(), EngineAccess.Member, MethodSignature.CreateStatic(corlib.Int64))
        {
            CilMethodBody = body
        };
        owner.Methods.Add(method);

        return method;
    }

    /// <summary>
    ///     Lists the instructions that move a range which passes the limit onto a word that is always there.
    /// </summary>
    public static IReadOnlyList<CilInstruction> Keep(
        MethodDefinition limit, CilLocalVariable inside, CilLocalVariable cursor, CilLocalVariable end)
    {
        var fits = new CilInstruction(CilOpCodes.Nop);

        return
        [
            new CilInstruction(CilOpCodes.Ldloc, end),
            new CilInstruction(CilOpCodes.Call, limit),
            new CilInstruction(CilOpCodes.Ble_Un, new CilInstructionLabel(fits)),
            new CilInstruction(CilOpCodes.Ldloc, inside),
            new CilInstruction(CilOpCodes.Stloc, cursor),
            new CilInstruction(CilOpCodes.Ldloc, inside),
            new CilInstruction(CilOpCodes.Ldc_I8, (long)sizeof(long)),
            new CilInstruction(CilOpCodes.Add),
            new CilInstruction(CilOpCodes.Stloc, end),
            fits
        ];
    }

    private static void ReadEnd(CilInstructionCollection il, CilLocalVariable header, int offset, CilLocalVariable end)
    {
        Read(il, header, offset, CilOpCodes.Ldind_U4);
        Read(il, header, offset + sizeof(uint), CilOpCodes.Ldind_U4);
        il.Add(CilOpCodes.Add);
        il.Add(CilOpCodes.Stloc, end);
    }

    private static void Read(CilInstructionCollection il, CilLocalVariable from, int offset, CilOpCode read)
    {
        il.Add(CilOpCodes.Ldloc, from);
        il.Add(CilOpCodes.Ldc_I8, (long)offset);
        il.Add(CilOpCodes.Add);
        il.Add(CilOpCodes.Conv_I);
        il.Add(read);
        if (read.Code is CilCode.Ldind_U4) il.Add(CilOpCodes.Conv_U8);
    }
}
