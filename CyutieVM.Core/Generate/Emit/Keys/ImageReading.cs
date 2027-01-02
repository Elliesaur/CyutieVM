using AsmResolver.DotNet;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Compile.Shaping.Engine;
using CyutieVM.Core.Generate.Emit.Host;

namespace CyutieVM.Core.Generate.Emit.Keys;

/// <summary>
///     Reads the running image. The numbers an engine computes with come out right only if the image is the one the
///     build wrote.
/// </summary>
internal sealed class ImageReading
{
    /// <summary>The routines one reading of the running code reads.</summary>
    private const int CodeReads = 3;

    /// <summary>The readings of the running code that also read the methods every other reading relies on.</summary>
    private const int WholeReads = 4;

    private const int MoreLooks = 15;

    private const int WordChecks = 3;

    /// <summary>The routines that must compute with numbers before an engine leaves its other numbers alone.</summary>
    private const int EnoughRoutines = 16;

    /// <summary>The same for an engine that looks at its process. It should go on with wrong results.</summary>
    private const int EnoughWithLooks = 4;

    /// <summary>How often a quick reading is made before its number is kept.</summary>
    private const long MostRepeats = 1024;

    private readonly IlTarget _target;
    private readonly List<Func<ReadingRequest, ImageSite>> _ways;
    private readonly List<Func<ReadingRequest, ImageSite>> _quick;
    private readonly List<Func<ReadingRequest, ImageSite>> _settled;
    private readonly Queue<Func<ReadingRequest, ImageSite>> _next = new();
    private readonly Func<ReadingRequest, ImageSite> _checksWord;
    private readonly RunWordProof? _word;

    public ImageReading(
        IlTarget target, KeySchedule keys, AlgorithmClones kept, BoundSystem system, int release,
        IReadOnlyList<string> expected, RunWordProof? word, IReadOnlyList<OfferKind> offers)
    {
        var isTied = system is not BoundSystem.None;
        _target = target;
        Calls = new CallForms(
            target, new MethodCopies(target), kept.Finds?.OfType, kept.Finds?.OfObject);
        Whole = ImageFold.Declare(target, keys);
        Slices = new ImageSlices(target, keys, Whole);
        Live = new LiveTables(target, keys);
        Code = new CodeReadings(target, keys);
        if (kept.Watches.Count > 0 || isTied)
        {
            Late = new LateNumbers(target, keys);
            Kept = new KeptNumbers(target, kept.Rests);
        }

        Facts = new FactReadings(target, keys);
        Asked = new RuntimeFactReadings(target, keys, kept.States, Calls);
        Metadata = new MetadataReadings(target, keys);
        Resources = new ResourceReadings(target, keys);
        Positions = new PositionReadings(target, keys, Calls);
        Pointers = isTied ? new PointerReadings(target, keys, release) : null;
        Anchors = new ImageAnchors(target, keys, Resources, Pointers);
        Compiled = new CompiledReadings(target, keys);
        Heard = kept.Hears is { } hears ? new HeardReadings(target, keys, hears) : null;
        _ways =
        [
            _ => Slices.Add(),
            asked => Code.Add(Read(asked.Methods)),
            asked => Facts.Add(asked.Methods),
            _ => Metadata.Add(),
            _ => Resources.Add(),
            _ => Positions.AddThrown(),
            _ => Positions.AddFramed(),
            .. kept.States.Keys.Order().Select<RuntimeFact, Func<ReadingRequest, ImageSite>>(
                fact => asked => Asked.Add(fact, asked.Methods)),
            .. (Pointers is null ? [] : PointerRoutes.All).Select<PointerRoute, Func<ReadingRequest, ImageSite>>(
                route => asked => Pointers!.Add(route, asked.Methods))
        ];

        Direct = isTied ? new ImageWayReadings(target, keys, kept.ImageWays, Calls, system, release) : null;
        _ways.AddRange((Direct?.Known ?? []).Select<ImageWay, Func<ReadingRequest, ImageSite>>(
            way => _ => Direct!.Add(way)));

        // Compiled code is read only when the build already depends on how the runtime compiles.
        if (Heard is { } heard) _ways.AddRange([_ => Compiled.Add(), _ => heard.Add()]);

        Watches = new WatchReadings(target, keys, kept.Watches, expected, word, Calls);
        _ways.AddRange(kept.Watches.Keys.Order().Select<ProcessWatch, Func<ReadingRequest, ImageSite>>(
            watch => asked => Watches.Add(watch, !asked.IsHot)));

        // A hook on a few routines is missed by the sites that look at others. Many sites look to catch it.
        if (kept.Watches.ContainsKey(ProcessWatch.Opened))
            _ways.AddRange(Enumerable.Repeat<Func<ReadingRequest, ImageSite>>(
                asked => Watches.Add(ProcessWatch.Opened, !asked.IsHot), MoreLooks));

        _word = word;
        _checksWord = _ => Watches.AddRunWord();
        if (word is not null) _ways.AddRange(Enumerable.Repeat(_checksWord, WordChecks));

        Offers = new OfferReadings(target, keys, kept.Offers, Calls);
        _ways.AddRange(offers.Select<OfferKind, Func<ReadingRequest, ImageSite>>(
            kind => _ => Offers.Add(kind)));

        // What reads a range of the image or code is laid out before the routines are settled.
        _settled =
        [
            asked => Facts.Add(asked.Methods),
            .. kept.States.Keys.Order().Select<RuntimeFact, Func<ReadingRequest, ImageSite>>(
                fact => asked => Asked.Add(fact, asked.Methods))
        ];
        _quick =
        [
            .. _settled,
            .. (Pointers is null ? [] : PointerRoutes.All).Select<PointerRoute, Func<ReadingRequest, ImageSite>>(
                route => asked => Pointers!.Add(route, asked.Methods))
        ];
    }

    public ImageFold Whole { get; }

    /// <summary>Gets the readings the engine's routines make for themselves.</summary>
    public ImageSlices Slices { get; }

    public CodeReadings Code { get; }

    /// <summary>
    ///     Gets the numbers the engine works out as it needs them. <c>null</c> means it neither looks at its process
    ///     nor is tied to a release.
    /// </summary>
    public LateNumbers? Late { get; }

    /// <summary>
    ///     Gets what drops the numbers the engine keeps. <c>null</c> means it keeps each for the whole run.
    /// </summary>
    public KeptNumbers? Kept { get; }

    public FactReadings Facts { get; }

    public RuntimeFactReadings Asked { get; }

    /// <summary>
    ///     Gets the routines that make a reading. Their code stays where it was when the reading was written.
    /// </summary>
    public HashSet<MethodDefinition> Placed { get; } = new(ReferenceEqualityComparer.Instance);

    public IReadOnlySet<MethodDefinition> Often { get; set; } = new HashSet<MethodDefinition>();

    /// <summary>Gets the methods of which something is recorded that depends on where their code is.</summary>
    public IEnumerable<MethodDefinition> Recorded =>
        Placed.Concat(Described)
            .Concat(Positions.Sites.Select(site => site.Routine))
            .Concat(Compiled.Sites.Select(site => site.Measured))
            .Concat(Heard?.Sites.Select(site => site.Measured) ?? [])
            .Concat([Whole.Read, Whole.Limit]);

    /// <summary>Gets the types whose attributes the runtime has to describe as the program runs.</summary>
    public IEnumerable<TypeDefinition> Attributed =>
        Asked.Sites.Where(site => site.Fact is RuntimeFact.Attribute).Select(site => site.About.Type);

    /// <summary>Gets the methods the runtime has to describe as the program runs.</summary>
    public IEnumerable<MethodDefinition> Described =>
        Code.Sites.SelectMany(site => site.Methods)
            .Concat(Asked.Sites.Where(site => site.Fact is RuntimeFact.Body).Select(site => site.About.Method));

    public MetadataReadings Metadata { get; }

    public ResourceReadings Resources { get; }

    /// <summary>Gets the readings of where the runtime says the engine's routines are.</summary>
    public PositionReadings Positions { get; }

    /// <summary>
    ///     Gets the readings at addresses that private members return. <c>null</c> means the build is not tied to a
    ///     release.
    /// </summary>
    public PointerReadings? Pointers { get; }

    public CompiledReadings Compiled { get; }

    /// <summary>
    ///     Gets the readings of what the runtime says as it compiles. <c>null</c> means the build does not depend on
    ///     how it compiles.
    /// </summary>
    public HeardReadings? Heard { get; }

    /// <summary>Gets the readings through the image and the file. <c>null</c> means the build is not bound.</summary>
    public ImageWayReadings? Direct { get; }

    public int Count => Repeated.Count() + (Direct?.Sites.Count ?? 0);

    /// <summary>
    ///     Gets the readings that can be made at any time. What is read from the file is read only once because the
    ///     file may have been replaced since the program started.
    /// </summary>
    public IEnumerable<ImageSite> Repeated =>
    [
        .. Slices.Sites, .. Code.Sites, .. Facts.Sites, .. Asked.Sites, .. Metadata.Sites, .. Resources.Sites,
        .. Positions.Sites, .. Pointers?.Sites ?? [], .. Compiled.Sites, .. Heard?.Sites ?? [], .. Watches.Sites,
        .. Offers.Sites
    ];

    public OfferReadings Offers { get; }

    public WatchReadings Watches { get; }

    /// <summary>Gets the tables the engine hides its live values with.</summary>
    public LiveTables Live { get; }

    public ImageAnchors Anchors { get; }

    public CallForms Calls { get; }

    public int Ways => _ways.Count;

    /// <summary>
    ///     Gets how many routines that compute with numbers are enough. With fewer the engine also hides numbers that
    ///     steer it because a program may never run the few there are.
    /// </summary>
    public int Enough => Watches.Kinds.Any() ? EnoughWithLooks : EnoughRoutines;

    /// <summary>Gets or sets how many of the readings change only numbers the program computes with.</summary>
    public int NumberSites { get; set; }

    /// <summary>
    ///     Chooses the readings of one routine. A slow one is joined by a quick one and kept under the number of the
    ///     quick one.
    /// </summary>
    public IReadOnlyList<ImageSite> Add(
        int count, MethodDefinition routine, IReadOnlyList<MethodDefinition> methods, Random draw, bool isHot)
    {
        var request = new ReadingRequest(methods, isHot);
        var canCheckWord = !SuppliesWord(routine);
        List<ImageSite> sites =
            [.. Enumerable.Range(0, count).Select(_ => Limited(Next(draw, canCheckWord)(request)))];
        if (Kept is null || !sites.Any(site => site.IsSlow)) return sites;

        if (!sites.Any(site => site.IsQuick))
            sites.Add(Limited(_quick[draw.Next(_quick.Count)](request)));

        return [.. sites.OrderByDescending(site => site.IsQuick)];
    }

    /// <summary>
    ///     Writes the readings of one routine. The quick ones must come first because an engine that drops its numbers
    ///     keeps the slow ones under the number of the first.
    /// </summary>
    public (List<CilInstruction> Instructions, List<HeldNumber> Numbers) Write(
        BodyEdit edit, IReadOnlyList<ImageSite> sites)
    {
        List<CilInstruction> il = [];
        List<HeldNumber> numbers = [];
        if (Kept is not null && sites.Any(site => site.IsSlow)) il.AddRange(Kept.DropAtWork());
        foreach (var site in sites)
        {
            var (read, number) = Write(edit, site, Kept is not null && site.IsSlow ? numbers[0] : null);
            il.AddRange(read);
            numbers.Add(number);
        }

        return (il, numbers);
    }

    public (List<CilInstruction> Instructions, HeldNumber Number) Write(
        BodyEdit edit, ImageSite site, HeldNumber? under)
    {
        return site.Write(edit, Calls, under, Kept?.Blank);
    }

    /// <summary>
    ///     Writes the method that reads the whole image and what drops the numbers. Call it after every other reading
    ///     is chosen.
    /// </summary>
    public void Finish(IReadOnlyList<MethodDefinition> routines)
    {
        var covers = Kept is null ? null : Limited(_settled[0](new ReadingRequest(routines, false)));
        Whole.WriteReader(this, covers);
        Kept?.Write(
        [
            Whole.Known,
            .. Repeated.Where(site => site.IsSlow || site.Uses is not null).Select(site => site.Known)
        ]);
    }

    // Every way is used in a random order before any is used again. A rewriter that knows only some ways then leaves
    // the others.
    private Func<ReadingRequest, ImageSite> Next(Random draw, bool canCheckWord)
    {
        var way = Next(draw);
        if (canCheckWord || way != _checksWord) return way;

        // It goes back after another way is found. It may be the last one of this order.
        var skipped = 0;
        for (; way == _checksWord; skipped++) way = Next(draw);
        for (; skipped > 0; skipped--) _next.Enqueue(_checksWord);

        return way;
    }

    private Func<ReadingRequest, ImageSite> Next(Random draw)
    {
        if (_next.Count == 0)
        {
            var order = _ways.ToArray();
            draw.Shuffle(order);
            foreach (var way in order) _next.Enqueue(way);
        }

        return _next.Dequeue();
    }

    /// <summary>
    ///     Chooses a quick reading for a body that is written once the routines of the engine are settled.
    /// </summary>
    public ImageSite AddSettled(IReadOnlyList<MethodDefinition> methods, Random draw)
    {
        return Limited(_settled[draw.Next(_settled.Count)](new ReadingRequest(methods, false)));
    }

    // A check of the run's value asks for the value. What supplies it would call itself forever.
    private bool SuppliesWord(MethodDefinition routine)
    {
        return _word?.Supplies is { } supplies && WatchReadings.Reached([supplies]).Contains(routine);
    }

    private ImageSite Limited(ImageSite site)
    {
        if (Kept is not null && site.IsQuick) site.Uses = new UseLimit(ReadingFields.Known(_target), MostRepeats);

        return site;
    }

    // Between them the readings of running code read each routine that makes a reading. The first ones also read the
    // methods every other reading relies on.
    private List<MethodDefinition> Read(IReadOnlyList<MethodDefinition> methods)
    {
        var made = Code.Sites.Count;
        List<MethodDefinition> read = made < WholeReads ? [Whole.Read, Whole.Limit] : [];
        for (var at = 0; at < CodeReads; at++)
        {
            var method = methods[(made * CodeReads + at) % methods.Count];
            if (!read.Contains(method)) read.Add(method);
        }

        return read;
    }

    private sealed record ReadingRequest(IReadOnlyList<MethodDefinition> Methods, bool IsHot);
}
