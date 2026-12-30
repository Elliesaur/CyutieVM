using System.Buffers.Binary;
using AsmResolver.DotNet;
using AsmResolver.PE;
using CyutieVM.Core.Compile.ParserTricks.Numbers;
using CyutieVM.Core.Generate.Emit.Keys;

namespace CyutieVM.Core.Compile.ParserTricks;

internal sealed class ParserTrickPlan
{
    private const string Purpose = "parser-tricks/v1";

    private const int CodeReadings = 2;

    private readonly ulong _seed;

    private ParserTrickPlan(IReadOnlyList<ParserTrick> tricks, ulong seed)
    {
        Tricks = tricks;
        _seed = seed;
    }

    public IReadOnlyList<ParserTrick> Tricks { get; }

    public IReadOnlyList<NumberTrick> Numbers => [.. Tricks.OfType<NumberTrick>()];

    /// <summary>
    ///     Gets the values the engine takes from the tricks. There are enough readings to read each trick at least
    ///     once.
    /// </summary>
    public IReadOnlyList<OfferKind> Offers
    {
        get
        {
            var tricks = Tricks.OfType<ImageTrick>().ToList();
            var readings = (tricks.Count + OfferSite.AtOnce - 1) / OfferSite.AtOnce;

            return
            [
                .. Enumerable.Repeat(OfferKind.Signatures, readings),
                .. Enumerable.Repeat(OfferKind.Bytes, readings),
                .. tricks.Select(trick => trick.Gives).OfType<OfferKind>().Distinct().Order()
                    .SelectMany(kind => Enumerable.Repeat(kind, CodeReadings))
            ];
        }
    }

    public static ParserTrickPlan? Create(CompileOptions options)
    {
        if (options.ParserTricks.Count == 0) return null;

        var seed = BinaryPrimitives.ReadUInt64LittleEndian(options.Keys.Subkey(Purpose, sizeof(ulong)));
        var random = new Random(unchecked((int)seed));
        var named = ParserTrickCatalog.Parse(options.ParserTricks);
        var tricks = ParserTrickCatalog.Tricks.Where(trick => named.Contains(trick.Name)).ToList();
        foreach (var rivals in tricks.Where(trick => trick.Slot is not null).GroupBy(trick => trick.Slot).ToList())
        {
            var kept = rivals.ElementAt(random.Next(rivals.Count()));
            tricks.RemoveAll(trick => trick.Slot == kept.Slot && trick != kept);
        }

        return new ParserTrickPlan(tricks, seed);
    }

    public ModuleEditor Prepare(ModuleDefinition module, ImageReading? reading)
    {
        var editor = new ModuleEditor(
            module, _seed,
            new HashSet<MethodDefinition>(reading?.Recorded ?? [], ReferenceEqualityComparer.Instance),
            reading?.Often ?? new HashSet<MethodDefinition>());
        foreach (var trick in Tricks.OfType<ImageTrick>())
        {
            editor.Start(trick.Name);
            trick.Prepare(editor);
        }

        reading?.Watches.Follow(editor.Moves);

        return editor;
    }

    public ImageEditor Apply(
        PEImage image, ModuleEditor prepared, Func<IMetadataMember, uint> rowOf,
        IEnumerable<MethodDefinition> described, IEnumerable<TypeDefinition> attributed)
    {
        var editor = new ImageEditor(image, _seed, described.Concat(prepared.Described).Select(rowOf))
        {
            Notes = prepared.Notes.ToDictionary(
                note => note.Key, note => (IReadOnlySet<uint>)note.Value.Select(rowOf).ToHashSet()),
            Shown = prepared.Described.Select(rowOf).ToHashSet(),
            Twins = prepared.Twins.ToDictionary(twin => rowOf(twin.Key), twin => rowOf(twin.Value)),
            Decoys = prepared.Decoys.Select(rowOf).ToHashSet(),
            Attributed = attributed.Select(rowOf).ToHashSet()
        };
        foreach (var trick in Tricks.OfType<ImageTrick>())
        {
            editor.Start(trick.Name);
            trick.Apply(editor);
        }

        editor.Save();

        return editor;
    }
}
