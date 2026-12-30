using System.Buffers.Binary;
using AsmResolver.DotNet;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Compile.Shaping.Engine;
using CyutieVM.Core.Generate.Emit.Analysis;

namespace CyutieVM.Core.Generate.Emit.Keys;

/// <summary>
///     Represents the numbers a routine of the engine works out anew as it runs from what it reads and finds at that
///     moment. The file, the compiler of the runtime and the memory of the process only ever have their hidden form.
/// </summary>
internal sealed class LateNumbers
{
    private const string Purpose = "late-numbers";

    /// <summary>The most routines that work their numbers out.</summary>
    private const int Most = 24;

    /// <summary>How often a routine looks at the process before it keeps what it found.</summary>
    private const long MostLooks = 32;

    /// <summary>The numbers a routine draws: what its hash starts as and what it gives two readings.</summary>
    private const int Numbers = 3;

    private const int FormAt = Numbers * sizeof(ulong) + 3 * sizeof(uint);

    private const int DrawnBytes = FormAt + HashForm.DrawnBytes + 2 * KeepForm.DrawnBytes;

    private readonly IlTarget _target;
    private readonly KeySchedule _keys;
    private readonly ulong _clean;
    private readonly List<StartNumber> _starts = [];

    public LateNumbers(IlTarget target, KeySchedule keys)
    {
        _target = target;
        _keys = keys;
        _clean = BinaryPrimitives.ReadUInt64LittleEndian(keys.Subkey($"{Purpose}/start/v1", sizeof(ulong)));
    }

    /// <summary>Gets how many routines work their numbers out.</summary>
    public int Count { get; private set; }

    /// <summary>
    ///     Picks routines that load numbers the program computes with and has them work the numbers out. The other
    ///     stated numbers are taken where there are too few of these. Call it once no pass changes a body again.
    /// </summary>
    public void Write(
        ModuleDefinition module, ImageReading reading, IReadOnlyList<MethodDefinition> routines,
        IReadOnlySet<CilInstruction> numbers, IReadOnlySet<CilInstruction> stated)
    {
        var draw = new Random(BinaryPrimitives.ReadInt32LittleEndian(_keys.Subkey($"{Purpose}/v1", sizeof(int))));
        List<(MethodDefinition Method, List<CilInstruction> Loads)> found = [.. Pick(routines, numbers, draw)];

        if (found.Count < reading.Enough)
            found.AddRange(Pick([.. routines.Except(found.Select(one => one.Method))], stated, draw));

        foreach (var (method, loads) in found)
        {
            if (Count == Most) break;
            if (BodyEdit.Open(method) is not { } edit) continue;

            Hide(edit, method, loads, reading, routines, draw);
            Count++;
        }

        if (Count > 0) WriteStart(module, reading);
    }

    private void Hide(
        BodyEdit edit, MethodDefinition method, IReadOnlyList<CilInstruction> loads, ImageReading reading,
        IReadOnlyList<MethodDefinition> routines, Random draw)
    {
        var drawn = _keys.Subkey($"{Purpose}/{Count}/v1", DrawnBytes);
        var forms = drawn.AsSpan(FormAt);
        var form = new HashForm(IndexAt(drawn, 0, HashForm.Count), forms);
        var keeps = new KeepForm(IndexAt(drawn, 1, KeepForm.Count), forms[HashForm.DrawnBytes..]);
        var importer = method.DeclaringModule!.DefaultImporter;

        var hash = edit.Fresh(StackWidth.Wide);
        var meant = NumberAt(drawn, 0);
        List<CilInstruction> rebuilt =
        [
            new CilInstruction(CilOpCodes.Ldc_I8, unchecked((long)meant)),
            new CilInstruction(CilOpCodes.Stloc, hash),
            new CilInstruction(CilOpCodes.Ldc_I8, unchecked((long)NumberAt(drawn, 1))),
            new CilInstruction(CilOpCodes.Call, reading.Whole.Read)
        ];
        form.Write(rebuilt, hash, importer);
        meant = form.Of(meant, reading.Whole.Of(NumberAt(drawn, 1)));

        var quick = reading.AddSettled(routines, draw);
        var cover = Mix(quick, null);

        // Nothing was found yet where the module has not started.
        var start = new StartNumber(
            ReadingFields.Known(_target), quick, NumberAt(drawn, 2), form,
            new KeepForm(
                IndexAt(drawn, 2, KeepForm.Count), forms[(HashForm.DrawnBytes + KeepForm.DrawnBytes)..]));
        var seen = edit.Fresh(StackWidth.Wide);
        CilInstruction[] nothing =
            [new CilInstruction(CilOpCodes.Ldc_I8, 0L), new CilInstruction(CilOpCodes.Stloc, seen)];
        var (kept, known) = start.Keeps.Write(edit, start.Known, seen, nothing, null, cover, reading.Kept!.Blank);
        rebuilt.AddRange(kept);
        rebuilt.AddRange(known.Load());
        form.Write(rebuilt, hash, importer);
        meant = form.Of(meant, form.Of(start.Given, _clean));
        _starts.Add(start);

        rebuilt.AddRange(reading.Kept!.DropAtWork());
        foreach (var watch in Watches(reading))
        {
            var look = reading.Watches.AddSettled(watch, Called(rebuilt));
            look.Uses = new UseLimit(ReadingFields.Known(_target), MostLooks);
            Mix(look, cover);
        }

        // What the numbers follow from stays on the stack while the routine runs and is the same in every run.
        var (hides, key) = keeps.Cover(edit, start.Known, hash, reading.Kept.Blank);
        rebuilt.AddRange(hides);
        var pad = edit.Fresh(StackWidth.Wide);
        foreach (var instruction in edit.Body.Instructions)
        {
            rebuilt.Add(instruction);
            if (!loads.Any(load => ReferenceEquals(load, instruction))) continue;

            var place = draw.NextInt64();
            instruction.Operand = (long)instruction.Operand! ^ unchecked((long)form.Of(meant, (ulong)place));
            rebuilt.AddRange(key.Load());
            rebuilt.Add(new CilInstruction(CilOpCodes.Stloc, pad));
            rebuilt.Add(new CilInstruction(CilOpCodes.Ldc_I8, place));
            form.Write(rebuilt, pad, importer);
            rebuilt.Add(new CilInstruction(CilOpCodes.Ldloc, pad));
            rebuilt.Add(new CilInstruction(CilOpCodes.Xor));
        }

        if (!edit.Replace(rebuilt)) throw new EmissionException($"{method.Name} cannot work out its numbers.");

        // The first code the runtime makes of a method keeps every value on the stack where others can read it.
        method.ImplAttributes |= MethodImplAttributes.AggressiveOptimization | MethodImplAttributes.NoInlining;

        return;

        HeldNumber Mix(ImageSite site, HeldNumber? under)
        {
            var (reads, number) = reading.Write(edit, site, under);
            rebuilt.AddRange(reads);
            rebuilt.AddRange(number.Load());
            form.Write(rebuilt, hash, importer);
            meant = form.Of(meant, site.Yields);

            return number;
        }
    }

    // Every routine looks for a debugger and for one of the other things as well.
    private IEnumerable<ProcessWatch> Watches(ImageReading reading)
    {
        var others = reading.Watches.Kinds.Where(watch => watch is not ProcessWatch.Attached).ToArray();
        if (reading.Watches.Kinds.Contains(ProcessWatch.Attached)) yield return ProcessWatch.Attached;
        if (others.Length > 0) yield return others[Count % others.Length];
    }

    // Every number also follows from what all the looks at the start of the module find. One trace of a hook therefore
    // makes all of them wrong. Each routine has a number of its own for that and one says nothing about another.
    private void WriteStart(ModuleDefinition module, ImageReading reading)
    {
        // A module constructor that was not there before has no instructions yet.
        var starts = module.GetOrCreateModuleConstructor();
        if (starts.CilMethodBody is { Instructions.Count: 0 } empty) empty.Instructions.Add(CilOpCodes.Ret);

        var edit = BodyEdit.Open(starts) ?? throw new EmissionException("The start of the module cannot be read.");
        var importer = module.DefaultImporter;
        var found = edit.Fresh(StackWidth.Wide);
        var first = new CilInstruction(CilOpCodes.Ldc_I8, 0L);
        var left = _clean;
        List<CilInstruction> il = [first, new CilInstruction(CilOpCodes.Stloc, found)];
        var (covers, cover) = reading.Write(edit, _starts[0].Covers, null);
        il.AddRange(covers);
        foreach (var watch in reading.Watches.Kinds.OrderDescending())
        {
            var look = reading.Watches.AddSettled(watch, Called(il));
            var (reads, number) = reading.Write(edit, look, cover);
            il.AddRange(reads);
            il.AddRange(number.Load());
            il.Add(new CilInstruction(CilOpCodes.Ldloc, found));
            il.Add(new CilInstruction(CilOpCodes.Xor));
            il.Add(new CilInstruction(CilOpCodes.Stloc, found));
            left ^= look.Yields;
        }

        first.Operand = unchecked((long)left);
        foreach (var start in _starts)
        {
            var number = edit.Fresh(StackWidth.Wide);
            List<CilInstruction> mixed =
            [
                new CilInstruction(CilOpCodes.Ldc_I8, unchecked((long)start.Given)),
                new CilInstruction(CilOpCodes.Stloc, number),
                new CilInstruction(CilOpCodes.Ldloc, found)
            ];
            start.Form.Write(mixed, number, importer);
            (covers, cover) = reading.Write(edit, start.Covers, null);
            il.AddRange(covers);
            il.AddRange(start.Keeps.Write(
                edit, start.Known, number, mixed, null, cover, reading.Kept!.Blank).Instructions);
        }

        if (!edit.Replace([.. il, .. edit.Body.Instructions]))
            throw new EmissionException("The start of the module does not hold the looks of its late numbers.");
    }

    private static IReadOnlyCollection<MethodDefinition> Called(IEnumerable<CilInstruction> instructions)
    {
        return WatchReadings.Reached(
            instructions.Select(instruction => instruction.Operand).OfType<MethodDefinition>()
                .Where(method => method is { CilMethodBody: not null, DeclaringType: not null }));
    }

    private static ulong NumberAt(ReadOnlySpan<byte> drawn, int which)
    {
        return BinaryPrimitives.ReadUInt64LittleEndian(drawn[(which * sizeof(ulong))..]);
    }

    private static int IndexAt(ReadOnlySpan<byte> drawn, int which, int count)
    {
        var index = BinaryPrimitives.ReadUInt32LittleEndian(
            drawn[(Numbers * sizeof(ulong) + which * sizeof(uint))..]);

        return (int)(index % (uint)count);
    }

    private static (MethodDefinition Method, List<CilInstruction> Loads)[] Pick(
        IReadOnlyList<MethodDefinition> routines, IReadOnlySet<CilInstruction> numbers, Random draw)
    {
        var picked = routines
            .Where(method => method is { IsStatic: true, IsConstructor: false, GenericParameters.Count: 0 })
            .Select(method => (Method: method, Loads: LoadsOf(method, numbers)))
            .Where(one => one.Loads.Count > 0)
            .ToArray();
        draw.Shuffle(picked);

        return picked;
    }

    private static List<CilInstruction> LoadsOf(MethodDefinition method, IReadOnlySet<CilInstruction> numbers)
    {
        return
        [
            .. (method.CilMethodBody?.Instructions ?? Enumerable.Empty<CilInstruction>())
                .Where(load => load.OpCode.Code is CilCode.Ldc_I8 && numbers.Contains(load))
        ];
    }

    private sealed record StartNumber(
        FieldDefinition Known, ImageSite Covers, ulong Given, HashForm Form, KeepForm Keeps);
}
