using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;

namespace CyutieVM.Core.Generate.Emit.Keys;

/// <summary>
///     Writes the method that finds where the metadata of the loaded image ends. A reading of a shortened image then
///     yields a wrong number and no fault.
/// </summary>
internal static class ImageLimit
{
    private const int HeaderBytes = 72;

    private const int MetadataAt = 8;

    private const int MetadataSizeAt = 12;

    /// <summary>Declares the method that returns the first address past the metadata.</summary>
    public static MethodDefinition Declare(IlTarget target, FieldDefinition slots, int headerAt, int headerRvaAt)
    {
        var owner = target.Holder;
        var corlib = owner.DeclaringModule!.CorLibTypeFactory;
        var at = new CilLocalVariable(corlib.Int64);
        var header = new CilLocalVariable(corlib.Int64);
        var body = new CilMethodBody { InitializeLocals = true };
        body.LocalVariables.Add(at);
        body.LocalVariables.Add(header);

        var il = body.Instructions;
        il.Add(CilOpCodes.Ldsflda, slots);
        il.Add(CilOpCodes.Conv_U8);
        il.Add(CilOpCodes.Stloc, at);
        il.Add(CilOpCodes.Ldloc, at);
        Read(il, at, headerAt, CilOpCodes.Ldind_I8);
        il.Add(CilOpCodes.Add);
        il.Add(CilOpCodes.Stloc, header);

        // If the header was moved no range fits and every reading is wrong.
        var states = new CilInstruction(CilOpCodes.Ldloc, header);
        Read(il, header, 0, CilOpCodes.Ldind_U4);
        il.Add(CilOpCodes.Ldc_I8, (long)HeaderBytes);
        il.Add(CilOpCodes.Beq, new CilInstructionLabel(states));
        il.Add(CilOpCodes.Ldloc, at);
        il.Add(CilOpCodes.Ret);

        // Both lie in one section and their distance is the same however the runtime maps the file.
        il.Add(states);
        Read(il, header, MetadataAt, CilOpCodes.Ldind_U4);
        il.Add(CilOpCodes.Add);
        Read(il, header, MetadataSizeAt, CilOpCodes.Ldind_U4);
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
