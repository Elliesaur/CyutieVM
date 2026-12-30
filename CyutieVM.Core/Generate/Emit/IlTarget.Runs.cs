using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using AsmResolver;
using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Generate.Emit.Keys;
using CyutieVM.Core.Generate.Emit.Memory;
using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Generate.Emit;

// Runs of values known to the compiler are image data copied into their extents by a loop. All runs of one engine share
// one table that is written after the drive.
internal sealed partial class IlTarget
{
    private const int WordBytes = 8;

    private readonly List<long> _runWords = [];

    private FieldDefinition? _runTable;

    private ApiState? _runImage;

    /// <summary>Gets the field that holds the table every run reads.</summary>
    public FieldDefinition? RunField => _runTable;

    public void WriteRun(ApiState extent, long from, IReadOnlyList<long> words)
    {
        FieldFor(extent);
        if (extent.Type.Bits != 64 || extent.Type.IsFloating)
            throw new EmissionException($"{extent} does not hold a value and a run of data is copied as values.");

        if (words.Count < 2)
        {
            foreach (var only in words)
                Write(extent, Constant(extent.Type, only), Constant(WordMasks.Word, from));

            return;
        }

        var table = RunTable();
        var keys = Keys;
        var mask = keys is { MasksRuns: true } ? RunMask.Derive(_naming.Next()) : null;
        keys?.CountRun(mask is not null);
        var offset = _runWords.Count;
        _runWords.AddRange(mask is null ? words : LockWords(mask, keys!, words));
        Open.State();

        MeaningValue? stream = null;
        MeaningValue? step = null;
        if (mask is not null)
        {
            step = keys!.Read(this, mask.Step);
            Load(keys.Read(this, mask.First));
            stream = Resolve(WordMasks.Word);
        }

        Push(WordMasks.Word, 0);
        var counter = Resolve(WordMasks.Word);
        var head = Label();
        var done = Label();

        Mark(head);
        GoToWhen(
            Compare(MeaningRelation.GreaterOrEqual, counter, Constant(WordMasks.Word, words.Count)), true, done);

        var read = Compute(MeaningEffect.Add, WordMasks.Word, [counter, Constant(WordMasks.Word, offset)]);
        var began = Code.Count;
        Code.Add(new CilInstruction(CilOpCodes.Ldsfld, table));

        Index(read, false);
        Code.Add(new CilInstruction(CilOpCodes.Ldelem_I8));
        Sited(_runImage!, began, false);
        var held = Resolve(extent.Type);
        var word = stream is null ? held : Compute(MeaningEffect.Xor, extent.Type, [held, stream]);
        var at = Compute(
            MeaningEffect.Add, WordMasks.Word, [counter, Constant(WordMasks.Word, from)]);

        Write(extent, word, at);

        if (stream is not null)
        {
            var stepped = Compute(
                MeaningEffect.Add,
                WordMasks.Word,
                [Compute(MeaningEffect.Multiply, WordMasks.Word, [stream, Constant(WordMasks.Word, mask!.Multiplier)]), step!]);
            Load(stepped);
            Code.Add(new CilInstruction(CilOpCodes.Stloc, _locals[stream]));
        }

        Load(counter);
        Push(WordMasks.Word, 1);
        Code.Add(new CilInstruction(CilOpCodes.Add));
        Code.Add(new CilInstruction(CilOpCodes.Stloc, _locals[counter]));
        GoTo(head);
        Mark(done);
    }

    private static long[] LockWords(RunMask mask, KeyWords keys, IReadOnlyList<long> words)
    {
        var first = keys.Meant(mask.First);
        var step = keys.Meant(mask.Step);
        var held = mask.Lock(words, first, step);
        if (!mask.Open(held, first, step).SequenceEqual(words))
            throw new EmissionException("A masked run does not open to the plain run at the believed key values.");

        return held;
    }

    /// <summary>Writes the table every run reads into the holder's initializer from image data.</summary>
    public void WriteRuns()
    {
        if (_runTable is null) return;

        var data = DataOf(_runWords);
        var code = Initialising().CilMethodBody!.Instructions;
        var at = code.Count - 1;
        code.Insert(at, new CilInstruction(CilOpCodes.Ldc_I4, _runWords.Count));
        code.Insert(at + 1, new CilInstruction(CilOpCodes.Newarr, _module.CorLibTypeFactory.UInt64.ToTypeDefOrRef()));
        code.Insert(at + 2, new CilInstruction(CilOpCodes.Dup));
        code.Insert(at + 3, new CilInstruction(CilOpCodes.Ldtoken, data));
        code.Insert(at + 4, new CilInstruction(
            CilOpCodes.Call,
            _module.DefaultImporter.ImportMethod(
                typeof(RuntimeHelpers).GetMethod(
                    nameof(RuntimeHelpers.InitializeArray), [typeof(Array), typeof(RuntimeFieldHandle)])
                ?? throw new EmissionException("The host has no array initialisation."))));
        code.Insert(at + 5, new CilInstruction(CilOpCodes.Stsfld, _runTable));
    }

    private FieldDefinition RunTable()
    {
        if (_runTable is not null) return _runTable;

        _runTable = new FieldDefinition(
            CreateName(), EngineAccess.Field, new FieldSignature(_module.CorLibTypeFactory.UInt64.MakeSzArrayType()));
        Holder.Fields.Add(_runTable);

        _runImage = new ApiState("the image table", WordMasks.Word, 1);
        _fields[_runImage] = _runTable;
        _claimedRuns.Add(_runImage);

        return _runTable;
    }

    private FieldDefinition DataOf(IReadOnlyList<long> words)
    {
        var blob = new byte[words.Count * WordBytes];
        for (var at = 0; at < words.Count; at++)
            BinaryPrimitives.WriteInt64LittleEndian(blob.AsSpan(at * WordBytes), words[at]);

        var layout = new TypeDefinition(
            null,
            CreateName(),
            TypeAttributes.NestedPrivate | TypeAttributes.Sealed | TypeAttributes.ExplicitLayout,
            _module.DefaultImporter.ImportType(typeof(ValueType)));

        layout.ClassLayout = new ClassLayout(1, (uint)blob.Length);
        Holder.NestedTypes.Add(layout);

        var data = new FieldDefinition(
            CreateName(), EngineAccess.Field | FieldAttributes.InitOnly, new FieldSignature(layout.ToTypeSignature()))
        {
            FieldRva = new DataSegment(blob),
            HasFieldRva = true
        };

        Holder.Fields.Add(data);

        return data;
    }
}
