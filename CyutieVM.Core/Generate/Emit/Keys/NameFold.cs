using AsmResolver;
using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using TypeAttributes = AsmResolver.PE.DotNet.Metadata.Tables.TypeAttributes;

namespace CyutieVM.Core.Generate.Emit.Keys;

/// <summary>Hashes the string heap of an artifact and rejects a run whose names differ from the built ones.</summary>
internal static class NameFold
{
    private const string Named = "folds-the-names";

    /// <summary>The offset of the slot that holds the distance from the slots to the heap.</summary>
    public const int DistanceAt = 0;

    public const int LengthAt = 8;

    public const int FoldAt = 16;

    public const int Slots = 24;

    public const ulong Basis = 0xE17609F0AADD5A03UL;

    public const ulong Prime = 0xF4DFB305A056D3DDUL;

    public static ApiMethod Shaped { get; } = new(Named, true, null, []);

    public static ApiMethod Declare(IEngineTarget target)
    {
        return target.DeclareHostCall(Named, Shaped.Result, Shaped.Parameters);
    }

    public static ApiMethod? FindHostCall(IEngineTarget target)
    {
        foreach (var hostCall in target.HostCalls)
            if (string.Equals(hostCall.Name, Named, StringComparison.Ordinal))
                return hostCall;

        return null;
    }

    public static FieldDefinition Lay(IlTarget target)
    {
        var owner = target.Holder;
        var module = owner.DeclaringModule
                     ?? throw new EmissionException("This engine's holder belongs to no module.");

        var shape = new TypeDefinition(
            null,
            target.NextName(),
            TypeAttributes.NestedPrivate | TypeAttributes.Sealed | TypeAttributes.ExplicitLayout,
            module.DefaultImporter.ImportType(typeof(ValueType)))
        {
            ClassLayout = new ClassLayout(1, Slots)
        };
        owner.NestedTypes.Add(shape);

        var slots = new FieldDefinition(
            target.NextName(),
            EngineAccess.Field,
            new FieldSignature(shape.ToTypeSignature()))
        {
            FieldRva = new DataSegment(new byte[Slots]),
            HasFieldRva = true
        };
        owner.Fields.Add(slots);

        return slots;
    }

    public static MethodDefinition SupplyTo(IlTarget target, FieldDefinition slots)
    {
        var owner = target.Holder;
        var module = owner.DeclaringModule
                     ?? throw new EmissionException("This engine's holder belongs to no module.");
        var corlib = module.CorLibTypeFactory;

        var side = new MethodDefinition(
            target.NextName(), EngineAccess.Member, MethodSignature.CreateStatic(corlib.Void));
        owner.Methods.Add(side);

        // Set once the heap has been hashed. The heap does not change during a run.
        var read = new FieldDefinition(target.NextName(), EngineAccess.Field, corlib.Int32);
        owner.Fields.Add(read);

        var body = new CilMethodBody { InitializeLocals = true };
        side.CilMethodBody = body;

        var at = new CilLocalVariable(corlib.Int64);
        var cursor = new CilLocalVariable(corlib.Int64);
        var ending = new CilLocalVariable(corlib.Int64);
        var expected = new CilLocalVariable(corlib.Int64);
        var folded = new CilLocalVariable(corlib.UInt64);
        body.LocalVariables.Add(at);
        body.LocalVariables.Add(cursor);
        body.LocalVariables.Add(ending);
        body.LocalVariables.Add(expected);
        body.LocalVariables.Add(folded);

        var il = body.Instructions;

        var again = new CilInstruction(CilOpCodes.Ret);
        il.Add(CilOpCodes.Ldsfld, read);
        il.Add(CilOpCodes.Brtrue, new CilInstructionLabel(again));

        il.Add(CilOpCodes.Ldsflda, slots);
        il.Add(CilOpCodes.Conv_I8);
        il.Add(CilOpCodes.Stloc, at);
        Slot(il, at, FoldAt);
        il.Add(CilOpCodes.Stloc, expected);

        // A fault in the try block must fail the comparison.
        il.Add(CilOpCodes.Ldloc, expected);
        il.Add(CilOpCodes.Not);
        il.Add(CilOpCodes.Stloc, folded);

        var after = new CilInstruction(CilOpCodes.Nop);
        var opens = il.Add(CilOpCodes.Ldloc, at);
        Slot(il, at, DistanceAt);
        il.Add(CilOpCodes.Add);
        il.Add(CilOpCodes.Stloc, cursor);
        il.Add(CilOpCodes.Ldloc, cursor);
        Slot(il, at, LengthAt);
        il.Add(CilOpCodes.Add);
        il.Add(CilOpCodes.Stloc, ending);
        il.Add(CilOpCodes.Ldc_I8, unchecked((long)Basis));
        il.Add(CilOpCodes.Stloc, folded);

        var tested = new CilInstruction(CilOpCodes.Ldloc, cursor);
        il.Add(CilOpCodes.Br, new CilInstructionLabel(tested));

        var steps = il.Add(CilOpCodes.Ldloc, folded);
        il.Add(CilOpCodes.Ldloc, cursor);
        il.Add(CilOpCodes.Conv_I);
        il.Add(CilOpCodes.Ldind_U1);
        il.Add(CilOpCodes.Conv_U8);
        il.Add(CilOpCodes.Xor);
        il.Add(CilOpCodes.Ldc_I8, unchecked((long)Prime));
        il.Add(CilOpCodes.Mul);
        il.Add(CilOpCodes.Stloc, folded);
        il.Add(CilOpCodes.Ldloc, cursor);
        il.Add(CilOpCodes.Ldc_I8, 1L);
        il.Add(CilOpCodes.Add);
        il.Add(CilOpCodes.Stloc, cursor);

        il.Add(tested);
        il.Add(CilOpCodes.Ldloc, ending);
        il.Add(CilOpCodes.Blt, new CilInstructionLabel(steps));
        il.Add(CilOpCodes.Leave, new CilInstructionLabel(after));

        var takes = il.Add(CilOpCodes.Pop);
        il.Add(CilOpCodes.Leave, new CilInstructionLabel(after));

        il.Add(after);
        var sound = new CilInstruction(CilOpCodes.Ldc_I4_1);
        il.Add(CilOpCodes.Ldloc, folded);
        il.Add(CilOpCodes.Ldloc, expected);
        il.Add(CilOpCodes.Beq, new CilInstructionLabel(sound));
        EngineRefusal.Throws(target, il, EngineRefusal.NamesMismatch);
        il.Add(sound);
        il.Add(CilOpCodes.Stsfld, read);
        il.Add(again);

        il.CalculateOffsets();
        body.ExceptionHandlers.Add(new CilExceptionHandler
        {
            HandlerType = CilExceptionHandlerType.Exception,
            ExceptionType = module.DefaultImporter.ImportType(typeof(Exception)),
            TryStart = new CilInstructionLabel(opens),
            TryEnd = new CilInstructionLabel(takes),
            HandlerStart = new CilInstructionLabel(takes),
            HandlerEnd = new CilInstructionLabel(after)
        });

        il.CalculateOffsets();
        target.Supply(Named, side);

        return side;
    }

    private static void Slot(CilInstructionCollection il, CilLocalVariable at, int offset)
    {
        il.Add(CilOpCodes.Ldloc, at);
        if (offset != 0)
        {
            il.Add(CilOpCodes.Ldc_I8, (long)offset);
            il.Add(CilOpCodes.Add);
        }

        il.Add(CilOpCodes.Conv_I);
        il.Add(CilOpCodes.Ldind_I8);
    }
}
