using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Generate.Providers.Store;

/// <summary>Divides the locations of a Store form between the ports for one direction of access.</summary>
internal sealed class PortDivision
{
    /// <summary>The number of cell slots in a class. The low bits of a position choose the slot.</summary>
    public const int Slots = 8;

    private const int LeastPorts = 8;

    private const int PortSpan = 3;

    private readonly long[] _starts;
    private readonly int[] _storageOf;
    private readonly Dictionary<LifetimeClass, int[]> _cells;

    private PortDivision(long named, long[] starts, int[] storageOf, Dictionary<LifetimeClass, int[]> cells)
    {
        Named = named;
        _starts = starts;
        _storageOf = storageOf;
        _cells = cells;
    }

    public int Storages => _storageOf.Max() + 1;

    public int Count => _starts.Length;

    public long Named { get; }

    /// <summary>Gets the classes that have cells in the order a router distinguishes them.</summary>
    public IReadOnlyList<LifetimeClass> CellClasses => [.. _cells.Keys];

    /// <summary>Gets the storages with cells in ascending order. Each keeps one array.</summary>
    public IReadOnlyList<int> CellStorages => [.. _cells.Keys.Select(StorageOfClass).Distinct().Order()];

    public static PortDivision Choose(
        WordStream words,
        long named,
        IReadOnlyList<LifetimeClass> cellClasses,
        int storages,
        PortDivision? sharing = null)
    {
        if (named < 1)
            throw new FormCompositionException(
                $"A Store form divides a named run of {named} locations between its ports and each port needs at least "
                + "one.");

        var starts = sharing?._starts ?? Starts(words, named);
        var storageOf = sharing?._storageOf ?? Apportioned(words, starts.Length, Math.Max(1, storages));
        var held = storageOf.Max() + 1;
        Dictionary<LifetimeClass, int[]> cells = [];
        var first = cellClasses.Count == 0 ? 0 : (int)(words.Next() % (ulong)cellClasses.Count);
        var dealt = (int)(words.Next() % (ulong)held);
        for (var at = 0; at < cellClasses.Count; at++)
        {
            var lifetime = cellClasses[(first + at) % cellClasses.Count];
            var storage = sharing is not null && sharing._cells.ContainsKey(lifetime)
                ? sharing.StorageOfClass(lifetime)
                : (dealt + at) % held;

            var order = Shuffled(words, starts.Length).Where(port => storageOf[port] == storage).ToArray();
            var slots = new int[Slots];
            for (var slot = 0; slot < Slots; slot++) slots[slot] = order[slot % order.Length];

            cells[lifetime] = slots;
        }

        return new PortDivision(named, starts, storageOf, cells);
    }

    public static PortDivision ReadFrom(FormParameters parameters, string direction, long named)
    {
        var count = parameters.Number(CountOf(direction));
        var starts = new long[count];
        for (var port = 1; port < count; port++) starts[port] = parameters.Number(StartOf(direction, port));

        Dictionary<LifetimeClass, int[]> cells = [];
        var order = parameters.Number(OrderOf(direction));
        foreach (var lifetime in StoredClasses.Every)
        {
            if (!parameters.Numbers.ContainsKey(CellsOf(direction, lifetime, 0))) continue;

            var slots = new int[Slots];
            for (var slot = 0; slot < Slots; slot++)
                slots[slot] = (int)parameters.Number(CellsOf(direction, lifetime, slot));

            cells[lifetime] = slots;
        }

        var ordered = cells
            .OrderBy(pair => ((long)pair.Key - order + StoredClasses.Every.Count) % StoredClasses.Every.Count)
            .ToDictionary(pair => pair.Key, pair => pair.Value);

        var storageOf = new int[count];
        for (var port = 0; port < count; port++)
            storageOf[port] = parameters.Numbers.TryGetValue(StorageOfPort(direction, port), out var stored)
                ? (int)stored
                : 0;

        var division = new PortDivision(named, starts, storageOf, ordered);
        division.AssertWhole(direction);

        return division;
    }

    public FormParameters Record(FormParameters parameters, string direction)
    {
        var stated = parameters.WithNumber(CountOf(direction), Count);
        for (var port = 1; port < Count; port++)
            stated = stated.WithNumber(StartOf(direction, port), _starts[port]);

        stated = stated.WithNumber(StoragesOf(direction), Storages);
        for (var port = 0; port < Count; port++)
            stated = stated.WithNumber(StorageOfPort(direction, port), _storageOf[port]);

        stated = stated.WithNumber(
            OrderOf(direction), _cells.Count == 0 ? 0 : (long)_cells.Keys.First());

        foreach (var (lifetime, slots) in _cells)
            for (var slot = 0; slot < Slots; slot++)
                stated = stated.WithNumber(CellsOf(direction, lifetime, slot), slots[slot]);

        return stated;
    }

    public long From(int port)
    {
        return _starts[port];
    }

    /// <summary>Returns the exclusive end of one port's part of the named run.</summary>
    public long To(int port)
    {
        return port + 1 < Count ? _starts[port + 1] : Named;
    }

    public int StorageOfPort(int port)
    {
        return _storageOf[port];
    }

    public int StorageOfClass(LifetimeClass lifetime)
    {
        return _storageOf[SlotsOf(lifetime)[0]];
    }

    /// <summary>
    /// Returns the storage of one location. The named run follows its port and any other location its class.
    /// </summary>
    public int StorageOf(LifetimeClass lifetime, ulong position)
    {
        return lifetime is LifetimeClass.Temporary && position < (ulong)Named
            ? _storageOf[PortOfNamed(position)]
            : StorageOfClass(lifetime);
    }

    /// <summary>
    /// Returns the index of one class's array in the order of <see cref="CellStorages" />. Null means no port has cells
    /// of the class.
    /// </summary>
    public int? ArrayOfClass(LifetimeClass lifetime)
    {
        if (!_cells.ContainsKey(lifetime)) return null;

        var arrays = CellStorages;
        var at = 0;
        while (arrays[at] != StorageOfClass(lifetime)) at++;

        return at;
    }

    /// <summary>Returns the array for one port's cells. When its storage has none, the result is null.</summary>
    public int? ArrayOfPort(int port)
    {
        var at = CellStorages.ToList().IndexOf(_storageOf[port]);

        return at < 0 ? null : at;
    }

    public IReadOnlyList<LifetimeClass> CellClassesOf(int port)
    {
        return [.. _cells.Where(pair => pair.Value.Contains(port)).Select(pair => pair.Key)];
    }

    public int PortOfCell(LifetimeClass lifetime, ulong position)
    {
        return SlotsOf(lifetime)[(int)(position & (Slots - 1))];
    }

    /// <summary>Returns the port of each cell slot of one class. The low bits of a position choose the slot.</summary>
    public IReadOnlyList<int> SlotsOf(LifetimeClass lifetime)
    {
        return _cells.TryGetValue(lifetime, out var slots)
            ? slots
            : throw new EmissionException(
                $"No port of this Store form has a cell of the {StoredClasses.Named(lifetime)} class.");
    }

    public IReadOnlyList<int> HoldersOf(LifetimeClass lifetime)
    {
        return [.. SlotsOf(lifetime).Distinct()];
    }

    /// <summary>Determines whether a program's temporaries fit in the named run at one location each.</summary>
    public bool CanDistribute(long count)
    {
        return count >= 1 && count < Named;
    }

    /// <summary>Returns the location of a program's nth ordinal when ordinals are dealt to each port in turn.</summary>
    public ulong GroupBlocks(long nth, int program)
    {
        if (nth < 0 || nth >= Named)
            throw new EmissionException(
                $"Ordinal {nth} is past the named run of {Named} locations this division has.");

        nth = (nth + (long)(unchecked((uint)program * 2654435761u) % (ulong)Named)) % Named;

        var narrowest = long.MaxValue;
        for (var port = 0; port < Count; port++) narrowest = Math.Min(narrowest, To(port) - From(port));

        if (nth < narrowest * Count) return (ulong)(From((int)(nth % Count)) + (nth / Count));

        var remaining = nth - (narrowest * Count);
        for (var offset = narrowest; ; offset++)
        {
            for (var port = 0; port < Count; port++)
            {
                if (From(port) + offset >= To(port)) continue;
                if (remaining-- == 0) return (ulong)(From(port) + offset);
            }
        }
    }

    public int PortOfNamed(ulong position)
    {
        if (position >= (ulong)Named)
            throw new EmissionException(
                $"Position {position} is past the named run of {Named} locations this division has.");

        var port = Count - 1;
        while ((ulong)_starts[port] > position) port--;

        return port;
    }

    public void AssertWhole(string direction)
    {
        if (Count < 1 || _starts[0] != 0)
            throw new EmissionException(
                $"The {direction} ports of a Store form begin the named run at {(Count < 1 ? -1 : _starts[0])} but the "
                + "first port must have its first location.");

        if (Count < LeastPorts && Named >= LeastPorts)
            throw new EmissionException(
                $"The {direction} access of a Store form is written as {Count} port over a named run of {Named} "
                + "locations. Every choice would expose the one routine that handles them all.");

        for (var port = 0; port < Count; port++)
        {
            if (From(port) < To(port)) continue;

            throw new EmissionException(
                $"The {direction} port {port} of a Store form has the named run from {From(port)} to {To(port)} and "
                + "that is not a location.");
        }

        foreach (var (lifetime, slots) in _cells)
        {
            foreach (var port in slots)
            {
                if (port >= 0 && port < Count) continue;

                throw new EmissionException(
                    $"The {direction} ports of a Store form name port {port} for the cells of the "
                    + $"{StoredClasses.Named(lifetime)} class but it is written as {Count}.");
            }

            if (slots.Select(port => _storageOf[port]).Distinct().Count() == 1) continue;

            throw new EmissionException(
                $"The {direction} ports of a Store form have the cells of the {StoredClasses.Named(lifetime)} class in "
                + "more than one storage but a cell is read in the storage it is written in.");
        }

        for (var storage = 0; storage < Storages; storage++)
        {
            if (_storageOf.Contains(storage)) continue;

            throw new EmissionException(
                $"The {direction} ports of a Store form choose {Storages} storages and none of the ports belongs "
                + $"to storage {storage}.");
        }
    }

    private static long[] Starts(WordStream words, long named)
    {
        var count = (int)Math.Min(named, LeastPorts + (long)(words.Next() % PortSpan));
        var starts = new long[count];
        for (var port = 1; port < count; port++)
        {
            var even = port * named / count;
            var swing = Math.Max(1, named / (2 * count));
            var chosen = even - (swing / 2) + (long)(words.Next() % (ulong)swing);
            starts[port] = Math.Clamp(chosen, starts[port - 1] + 1, named - (count - port));
        }

        return starts;
    }

    private static int[] Apportioned(WordStream words, int count, int storages)
    {
        var held = Math.Min(storages, count);
        var storageOf = new int[count];
        var order = Shuffled(words, count);
        for (var at = 0; at < count; at++) storageOf[order[at]] = at % held;

        return storageOf;
    }

    private static int[] Shuffled(WordStream words, int count)
    {
        var order = new int[count];
        for (var at = 0; at < count; at++) order[at] = at;

        for (var at = count - 1; at > 0; at--)
        {
            var other = (int)(words.Next() % (ulong)(at + 1));
            (order[at], order[other]) = (order[other], order[at]);
        }

        return order;
    }

    private static string CountOf(string direction)
    {
        return $"{direction}-ports";
    }

    private static string StartOf(string direction, int port)
    {
        return $"{direction}-port-{port}-from";
    }

    private static string StoragesOf(string direction)
    {
        return $"{direction}-storages";
    }

    private static string StorageOfPort(string direction, int port)
    {
        return $"{direction}-port-{port}-storage";
    }

    private static string OrderOf(string direction)
    {
        return $"{direction}-first-cells";
    }

    private static string CellsOf(string direction, LifetimeClass lifetime, int slot)
    {
        return $"{direction}-{StoredClasses.Named(lifetime)}-cells-slot-{slot}-port";
    }
}
