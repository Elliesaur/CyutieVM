using System.Buffers.Binary;
using AsmResolver;
using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Compile.Shaping.Engine;
using CyutieVM.Core.Generate.Emit.Analysis;

namespace CyutieVM.Core.Generate.Emit.Keys;

/// <summary>
///     Hashes the data, the code and the metadata of the loaded artifact into a number that other readings mix in.
/// </summary>
internal sealed class ImageFold
{
    /// <summary>The number of ranges hashed. There is one on each side of the slots.</summary>
    private const int Ranges = 2;

    /// <summary>The size of the distance and length of one range. The slots start with these.</summary>
    private const int RangeBytes = 16;

    /// <summary>The offset of the slot that turns the hash of the built image into <see cref="Value" />.</summary>
    private const int CorrectionAt = Ranges * RangeBytes;

    /// <summary>The offset of the slot that holds the address of the .NET header in the image.</summary>
    private const int HeaderRvaAt = CorrectionAt + sizeof(ulong);

    /// <summary>The offset of the slot that holds the size the .NET header gives for itself.</summary>
    private const int HeaderSizeAt = HeaderRvaAt + sizeof(ulong);

    private const int SlotBytes = HeaderSizeAt + sizeof(ulong);

    /// <summary>The bytes that choose which forms are used. Their constants follow.</summary>
    private const int FormsAt = 2 * sizeof(uint);

    private const ulong Basis = 0x9D3A6C51F0E82B47UL;

    private const ulong Prime = 0xD6E8FEB86659FD93UL;

    private const int Shift = 29;

    private readonly KeepForm _keeps;
    private readonly HashForm _tells;

    private ImageFold(
        FieldDefinition slots, FieldDefinition known, MethodDefinition read, MethodDefinition limit, ulong value,
        KeepForm keeps, HashForm tells)
    {
        _keeps = keeps;
        _tells = tells;
        Known = known;
        Slots = slots;
        Read = read;
        Limit = limit;
        Value = value;
    }

    public FieldDefinition Slots { get; }

    public FieldDefinition Known { get; }

    /// <summary>
    ///     Gets the method that mixes the value into a given number to keep any two callers from seeing the same
    ///     result.
    /// </summary>
    public MethodDefinition Read { get; }

    /// <summary>Gets the method that returns the first address past the image.</summary>
    public MethodDefinition Limit { get; }

    public ulong Value { get; }

    /// <summary>Declares the slots and the method that reads the image. The method's body is written later.</summary>
    public static ImageFold Declare(IlTarget target, KeySchedule keys)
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
            ClassLayout = new ClassLayout(1, SlotBytes)
        };
        owner.NestedTypes.Add(shape);

        var slots = new FieldDefinition(
            target.NextName(), EngineAccess.Field, new FieldSignature(shape.ToTypeSignature()))
        {
            FieldRva = new DataSegment(new byte[SlotBytes]),
            HasFieldRva = true
        };
        owner.Fields.Add(slots);

        var value = BinaryPrimitives.ReadUInt64LittleEndian(keys.Subkey("image-fold/v1", sizeof(ulong)));

        var drawn = keys.Subkey("image-fold/forms/v1", FormsAt + KeepForm.DrawnBytes + HashForm.DrawnBytes);
        var keeps = new KeepForm(
            (int)(BinaryPrimitives.ReadUInt32LittleEndian(drawn) % (uint)KeepForm.Count), drawn.AsSpan(FormsAt));
        var tells = new HashForm(
            (int)(BinaryPrimitives.ReadUInt32LittleEndian(drawn.AsSpan(sizeof(uint))) % (uint)HashForm.Count),
            drawn.AsSpan(FormsAt + KeepForm.DrawnBytes));
        var known = ReadingFields.Known(target);

        var read = new MethodDefinition(
            target.NextName(), EngineAccess.Member,
            MethodSignature.CreateStatic(module.CorLibTypeFactory.UInt64, [module.CorLibTypeFactory.UInt64]))
        {
            ImplAttributes = MethodImplAttributes.NoInlining,
            CilMethodBody = Unwritten()
        };
        owner.Methods.Add(read);

        return new ImageFold(
            slots, known, read, ImageLimit.Declare(target, slots, 0, HeaderRvaAt, HeaderSizeAt), value,
            keeps, tells);
    }

    /// <summary>
    ///     Returns what <see cref="Read" /> returns for a number if the image is the one the build wrote.
    /// </summary>
    public ulong Of(ulong number)
    {
        return _tells.Of(number, Value);
    }

    /// <summary>
    ///     Writes the body of <see cref="Read" />. The passes that harden the engine must run first because they hide
    ///     constants under numbers that wait for what this method returns.
    /// </summary>
    public void WriteReader(ImageReading reading, ImageSite? covers)
    {
        // An earlier pass may have wrapped the placeholder body in a protected region.
        Read.CilMethodBody = Unwritten();
        var edit = BodyEdit.Open(Read) ?? throw new EmissionException("The reading of the image has no body.");
        var at = edit.Fresh(StackWidth.Wide);
        var cursor = edit.Fresh(StackWidth.Wide);
        var end = edit.Fresh(StackWidth.Wide);
        var hash = edit.Fresh(StackWidth.Wide);
        var told = edit.Fresh(StackWidth.Wide);
        List<CilInstruction> read =
        [
            new CilInstruction(CilOpCodes.Ldsflda, Slots),
            new CilInstruction(CilOpCodes.Conv_I8),
            new CilInstruction(CilOpCodes.Stloc, at),
            new CilInstruction(CilOpCodes.Ldc_I8, unchecked((long)Basis)),
            new CilInstruction(CilOpCodes.Stloc, hash)
        ];
        for (var range = 0; range < Ranges; range++) HashRange(read, range * RangeBytes, at, cursor, end, hash);

        read.Add(new CilInstruction(CilOpCodes.Ldloc, hash));
        read.AddRange(Slot(at, CorrectionAt));
        read.Add(new CilInstruction(CilOpCodes.Xor));
        read.Add(new CilInstruction(CilOpCodes.Stloc, hash));

        List<CilInstruction> il = [];
        HeldNumber? under = null;
        if (covers is not null) (il, under) = reading.Write(edit, covers, null);
        var (kept, number) = _keeps.Write(edit, Known, hash, read, null, under, reading.Kept?.Blank);
        il.AddRange(kept);
        il.Add(new CilInstruction(CilOpCodes.Ldarg_0));
        il.Add(new CilInstruction(CilOpCodes.Stloc, told));
        il.AddRange(number.Load());
        _tells.Write(il, told, Slots.DeclaringModule!.DefaultImporter);
        il.Add(new CilInstruction(CilOpCodes.Ldloc, told));
        il.Add(new CilInstruction(CilOpCodes.Ret));
        if (!edit.Replace(il)) throw new EmissionException("The reading of the image left no valid body.");

        // The first code the runtime makes of a method would leave the hash on the stack.
        if (covers is not null) Read.ImplAttributes |= MethodImplAttributes.AggressiveOptimization;

        // This is wrapped here like every other body of the module because a later change would alter the measured
        // length.
        BodyRegionWrap.Wrap(Read);
    }

    public void Fill(Span<byte> slots, ReadOnlySpan<byte> content, int at, uint headerRva)
    {
        var after = at + SlotBytes;
        BinaryPrimitives.WriteInt64LittleEndian(slots, -at);
        BinaryPrimitives.WriteInt64LittleEndian(slots[sizeof(long)..], at);
        BinaryPrimitives.WriteInt64LittleEndian(slots[RangeBytes..], SlotBytes);
        BinaryPrimitives.WriteInt64LittleEndian(slots[(RangeBytes + sizeof(long))..], content.Length - after);

        var hash = Hash(content[after..], Hash(content[..at], Basis));
        BinaryPrimitives.WriteUInt64LittleEndian(slots[CorrectionAt..], hash ^ Value);
        BinaryPrimitives.WriteInt64LittleEndian(slots[HeaderRvaAt..], headerRva);

        // The content starts with the header and the header starts with its size.
        BinaryPrimitives.WriteInt64LittleEndian(
            slots[HeaderSizeAt..], BinaryPrimitives.ReadUInt32LittleEndian(content));
    }

    /// <summary>Hashes a range of at least eight bytes as the artifact does.</summary>
    public static ulong Hash(ReadOnlySpan<byte> content, ulong hash)
    {
        hash = unchecked((hash ^ BinaryPrimitives.ReadUInt64LittleEndian(content)) * Prime);
        for (var at = content.Length % sizeof(ulong); at < content.Length; at += sizeof(ulong))
        {
            hash = unchecked((hash ^ BinaryPrimitives.ReadUInt64LittleEndian(content[at..])) * Prime);
            hash ^= hash >> Shift;
        }

        return hash;
    }

    private static CilMethodBody Unwritten()
    {
        return new CilMethodBody
        {
            InitializeLocals = true,
            Instructions = { { CilOpCodes.Ldc_I8, 0L }, CilOpCodes.Ret }
        };
    }

    private void HashRange(
        List<CilInstruction> il, int slot,
        CilLocalVariable at, CilLocalVariable cursor, CilLocalVariable end, CilLocalVariable hash)
    {
        il.Add(new CilInstruction(CilOpCodes.Ldloc, at));
        il.AddRange(Slot(at, slot));
        il.Add(new CilInstruction(CilOpCodes.Add));
        il.Add(new CilInstruction(CilOpCodes.Stloc, cursor));
        il.Add(new CilInstruction(CilOpCodes.Ldloc, cursor));
        il.AddRange(Slot(at, slot + sizeof(long)));
        il.Add(new CilInstruction(CilOpCodes.Add));
        il.Add(new CilInstruction(CilOpCodes.Stloc, end));
        il.AddRange(ImageLimit.Keep(Limit, at, cursor, end));

        // The first word is hashed before the loop and the loop starts after the bytes that fill no whole word.
        il.AddRange(MixWord(cursor, hash));
        il.Add(new CilInstruction(CilOpCodes.Ldloc, cursor));
        il.Add(new CilInstruction(CilOpCodes.Ldloc, end));
        il.Add(new CilInstruction(CilOpCodes.Ldloc, cursor));
        il.Add(new CilInstruction(CilOpCodes.Sub));
        il.Add(new CilInstruction(CilOpCodes.Ldc_I8, (long)(sizeof(ulong) - 1)));
        il.Add(new CilInstruction(CilOpCodes.And));
        il.Add(new CilInstruction(CilOpCodes.Add));
        il.Add(new CilInstruction(CilOpCodes.Stloc, cursor));

        var test = new CilInstruction(CilOpCodes.Ldloc, cursor);
        var step = MixWord(cursor, hash);
        il.Add(new CilInstruction(CilOpCodes.Br, new CilInstructionLabel(test)));
        il.AddRange(step);
        il.Add(new CilInstruction(CilOpCodes.Ldloc, hash));
        il.Add(new CilInstruction(CilOpCodes.Ldloc, hash));
        il.Add(new CilInstruction(CilOpCodes.Ldc_I4, Shift));
        il.Add(new CilInstruction(CilOpCodes.Shr_Un));
        il.Add(new CilInstruction(CilOpCodes.Xor));
        il.Add(new CilInstruction(CilOpCodes.Stloc, hash));
        il.Add(new CilInstruction(CilOpCodes.Ldloc, cursor));
        il.Add(new CilInstruction(CilOpCodes.Ldc_I8, (long)sizeof(ulong)));
        il.Add(new CilInstruction(CilOpCodes.Add));
        il.Add(new CilInstruction(CilOpCodes.Stloc, cursor));

        il.Add(test);
        il.Add(new CilInstruction(CilOpCodes.Ldloc, end));
        il.Add(new CilInstruction(CilOpCodes.Blt, new CilInstructionLabel(step[0])));
    }

    private static List<CilInstruction> MixWord(CilLocalVariable cursor, CilLocalVariable hash)
    {
        return
        [
            new CilInstruction(CilOpCodes.Ldloc, hash),
            new CilInstruction(CilOpCodes.Ldloc, cursor),
            new CilInstruction(CilOpCodes.Conv_I),
            new CilInstruction(CilOpCodes.Ldind_I8),
            new CilInstruction(CilOpCodes.Xor),
            new CilInstruction(CilOpCodes.Ldc_I8, unchecked((long)Prime)),
            new CilInstruction(CilOpCodes.Mul),
            new CilInstruction(CilOpCodes.Stloc, hash)
        ];
    }

    private static List<CilInstruction> Slot(CilLocalVariable at, int offset)
    {
        return
        [
            new CilInstruction(CilOpCodes.Ldloc, at),
            new CilInstruction(CilOpCodes.Ldc_I8, (long)offset),
            new CilInstruction(CilOpCodes.Add),
            new CilInstruction(CilOpCodes.Conv_I),
            new CilInstruction(CilOpCodes.Ldind_I8)
        ];
    }
}
