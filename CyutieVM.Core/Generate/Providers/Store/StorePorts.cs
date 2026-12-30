using System.Runtime.CompilerServices;
using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Providers.Masking;

namespace CyutieVM.Core.Generate.Providers.Store;

/// <summary>The ports behind a Store form's router for one direction of access.</summary>
internal sealed class StorePorts
{
    private static readonly ConditionalWeakTable<ApiMethod, StorePorts> Published = new();

    private readonly SiteRelation[] _relations;
    private readonly SortedSet<string> _hostedBy = new(StringComparer.Ordinal);

    private StorePorts(
        IReadOnlyList<ApiMethod> ports,
        PortDivision division,
        SiteRelation relation,
        ApiMethod hosted,
        ApiMethod? constants,
        ApiMethod? hostedConstants,
        ApiMethod? carried)
    {
        Ports = ports;
        Division = division;
        Relation = relation;
        Hosted = hosted;
        Constants = constants;
        HostedConstants = hostedConstants;
        Stored = carried;
        _relations = [.. Enumerable.Range(0, division.Storages).Select(relation.Of)];
    }

    public IReadOnlyList<ApiMethod> Ports { get; }

    public PortDivision Division { get; }

    /// <summary>Gets the relation written at each site of this access. It is chosen for the first storage.</summary>
    public SiteRelation Relation { get; }

    /// <summary>Gets the routine that relates over the router for a location chosen at run time.</summary>
    public ApiMethod Hosted { get; }

    /// <summary>
    /// Gets the routine that stores a value over the router for a location chosen at run time. May be null.
    /// </summary>
    public ApiMethod? Stored { get; }

    public ApiMethod? Constants { get; }

    public ApiMethod? HostedConstants { get; }

    public IEnumerable<ApiMethod> Routines =>
        [.. Ports, Hosted, .. Constants is { } constants ? [constants] : (ApiMethod[])[],
            .. HostedConstants is { } hosted ? [hosted] : (ApiMethod[])[],
            .. Stored is { } carried ? [carried] : (ApiMethod[])[]];

    /// <summary>Gets the number of sites that relate a value themselves and call its port.</summary>
    public int Sites { get; private set; }

    /// <summary>
    ///     Gets the number of sites whose storage is unknown at build time. They call <see cref="Hosted" />.
    /// </summary>
    public int HostedSites { get; private set; }

    public IReadOnlyCollection<string> HostedBy => _hostedBy;

    public static void Publish(
        ApiMethod router,
        IReadOnlyList<ApiMethod> ports,
        PortDivision division,
        SiteRelation relation,
        ApiMethod hosted,
        ApiMethod? constants = null,
        ApiMethod? hostedConstants = null,
        ApiMethod? carried = null)
    {
        if (ports.Count != division.Count)
            throw new EmissionException(
                $"A division names {division.Count} ports and {ports.Count} were declared for {router}.");

        Published.AddOrUpdate(
            router, new StorePorts([.. ports], division, relation, hosted, constants, hostedConstants, carried));
    }

    /// <summary>Returns the ports behind a published routine. When it routes none, the result is null.</summary>
    public static StorePorts? Behind(ApiMethod router)
    {
        return Published.TryGetValue(router, out var ports) ? ports : null;
    }

    public static MeaningValue? Calling(
        IEngineTarget target, ApiMethod access, IReadOnlyList<MeaningValue> arguments)
    {
        if (Behind(access) is not { } ports) return target.Call(access, arguments);

        if (ports.Constants is { } constants && ports.IsConstantClass(arguments))
            return target.Call(constants, [arguments[1]]);

        return ports.PortFor(arguments) is { } port
            ? target.Call(ports.Ports[port], arguments)
            : target.Call(access, arguments);
    }

    public SiteRelation RelationOf(int storage)
    {
        return _relations[storage];
    }

    /// <summary>
    /// Returns the storage named by a call's constant class and position. When it names none, the result is null.
    /// </summary>
    public int? StorageNamed(IReadOnlyList<MeaningValue> arguments)
    {
        if (arguments.Count < 2 || arguments[0].Lifetime is not LifetimeClass.Constant) return null;

        var lifetime = (LifetimeClass)arguments[0].Bits;
        if (!StoredClasses.Every.Contains(lifetime)) return null;

        if (lifetime is LifetimeClass.Temporary)
        {
            if (arguments[1].Lifetime is not LifetimeClass.Constant) return null;

            var position = unchecked((ulong)arguments[1].Bits);
            if (position < (ulong)Division.Named)
                return Division.StorageOfPort(Division.PortOfNamed(position));
        }

        return Division.CellClasses.Contains(lifetime) ? Division.StorageOfClass(lifetime) : null;
    }

    public void CountSite()
    {
        Sites++;
    }

    public void CountHostedSite()
    {
        HostedSites++;
    }

    public void CountHostedCaller(string caller)
    {
        _hostedBy.Add(caller);
    }

    /// <summary>Writes the router. It checks for a location in the named run and then picks its port.</summary>
    public static void WriteRouter(
        IEngineTarget target,
        ApiMethod router,
        ApiMethod held,
        IReadOnlyList<ApiMethod> ports,
        PortDivision division)
    {
        var received = target.Begin(router);
        var (lifetime, position) = received;
        var cells = target.Label();
        target.GoToWhen(Temporary(target, lifetime), false, cells);

        var inNamed = target.Call(held, [lifetime, position])
                      ?? throw new EmissionException(
                          $"The named run holds an integer but {held} returned no value.");

        target.GoToWhen(inNamed, false, cells);
        for (var port = 0; port < ports.Count - 1; port++)
        {
            var past = target.Label();
            var below = WordMasks.AtMost(
                target, position, target.Constant(WordMasks.Word, division.To(port) - 1));

            target.GoToWhen(below, false, past);
            Forward(target, router, ports[port], received);
            target.Mark(past);
        }

        Forward(target, router, ports[^1], received);

        target.Mark(cells);
        var classes = division.CellClasses;
        for (var at = 0; at < classes.Count - 1; at++)
        {
            var past = target.Label();
            var same = WordMasks.Same(
                target,
                lifetime,
                target.Constant(WordMasks.Word, StoredClasses.Ordinal(classes[at])));

            target.GoToWhen(same, false, past);
            ForwardCells(target, router, ports, received, division, classes[at]);
            target.Mark(past);
        }

        if (classes.Count > 0)
            ForwardCells(target, router, ports, received, division, classes[^1]);
        else
            Forward(target, router, ports[^1], received);

        target.End();
    }

    public static void WriteConstantRead(
        IEngineTarget target, ApiMethod reads, ApiMethod addresses, ApiState cells)
    {
        var position = target.Begin(reads)[0];
        var named = target.Constant(WordMasks.Word, StoredClasses.Ordinal(LifetimeClass.Constant));
        var address = target.Call(addresses, [named, position])
                      ?? throw new EmissionException(
                          "The address of a location is an integer and this routine returned none.");

        target.Return(target.Read(cells, address));
        target.End();
    }

    /// <summary>
    /// Writes the branch of a port that has both cells and a run. Returns the label of the cells path.
    /// </summary>
    public static EngineLabel? WriteCellsBranch(
        IEngineTarget target,
        ApiMethod held,
        IReadOnlyList<MeaningValue> received,
        PortDivision division,
        int port)
    {
        var cells = division.CellClassesOf(port);
        if (cells.Count == 0) return null;

        var elsewhere = target.Label();
        target.GoToWhen(Temporary(target, received[0]), false, elsewhere);
        if (!cells.Contains(LifetimeClass.Temporary)) return elsewhere;

        var inNamed = target.Call(held, [received[0], received[1]])
                      ?? throw new EmissionException($"The named run holds an integer but {held} returned no value.");

        target.GoToWhen(inNamed, false, elsewhere);

        return elsewhere;
    }

    private bool IsConstantClass(IReadOnlyList<MeaningValue> arguments)
    {
        return arguments.Count == 2
               && arguments[0].Lifetime is LifetimeClass.Constant
               && (LifetimeClass)arguments[0].Bits is LifetimeClass.Constant;
    }

    private int? PortFor(IReadOnlyList<MeaningValue> arguments)
    {
        if (arguments.Count < 2 || arguments[0].Lifetime is not LifetimeClass.Constant) return null;

        var lifetime = (LifetimeClass)arguments[0].Bits;
        if (!StoredClasses.Every.Contains(lifetime)) return null;

        var positioned = arguments[1].Lifetime is LifetimeClass.Constant;
        if (lifetime is LifetimeClass.Temporary)
        {
            if (!positioned) return null;

            var position = unchecked((ulong)arguments[1].Bits);
            if (position < (ulong)Division.Named) return Division.PortOfNamed(position);
        }

        if (!Division.CellClasses.Contains(lifetime)) return null;

        if (positioned) return Division.PortOfCell(lifetime, unchecked((ulong)arguments[1].Bits));

        var holders = Division.HoldersOf(lifetime);

        return holders[(int)(unchecked((uint)arguments[1].Id) % (uint)holders.Count)];
    }

    private static MeaningValue Temporary(IEngineTarget target, MeaningValue classWord)
    {
        return WordMasks.Same(
            target, classWord, target.Constant(WordMasks.Word, StoredClasses.Ordinal(LifetimeClass.Temporary)));
    }

    private static void ForwardCells(
        IEngineTarget target,
        ApiMethod router,
        IReadOnlyList<ApiMethod> ports,
        IReadOnlyList<MeaningValue> received,
        PortDivision division,
        LifetimeClass lifetime)
    {
        var slots = division.SlotsOf(lifetime);
        var slot = WordMasks.Both(target, received[1], target.Constant(WordMasks.Word, PortDivision.Slots - 1));
        for (var at = 0; at < slots.Count - 1; at++)
        {
            var past = target.Label();
            var same = WordMasks.Same(target, slot, target.Constant(WordMasks.Word, at));

            target.GoToWhen(same, false, past);
            Forward(target, router, ports[slots[at]], received);
            target.Mark(past);
        }

        Forward(target, router, ports[slots[^1]], received);
    }

    private static void Forward(
        IEngineTarget target, ApiMethod router, ApiMethod port, IReadOnlyList<MeaningValue> received)
    {
        var returned = target.Call(port, received);
        if (router.Result is null)
        {
            target.Return(null);

            return;
        }

        target.Return(
            returned ?? throw new EmissionException($"{port} returns no value but {router} returns one."));
    }
}
