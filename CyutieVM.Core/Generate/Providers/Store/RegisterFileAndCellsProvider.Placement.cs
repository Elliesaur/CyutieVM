namespace CyutieVM.Core.Generate.Providers.Store;

internal sealed partial class RegisterFileAndCellsProvider
{
    private const int DefaultPoolStart = 3;

    private const int SpillReloadHeadroom = 4;

    /// <summary>Places each value in the lowest register that no clashing value uses.</summary>
    public static ValueHomes<TValue> PlaceByInterference<TValue>(
        IReadOnlyList<TValue> order,
        IReadOnlyDictionary<TValue, IReadOnlySet<TValue>> clashes,
        IReadOnlyDictionary<TValue, byte> pinned,
        RegisterFileInfo file)
        where TValue : notnull
    {
        var pool = Pool(file);
        var registers = new Dictionary<TValue, byte>();
        var cells = new Dictionary<TValue, int>();
        var next = 0;

        foreach (var value in order)
        {
            if (pinned.TryGetValue(value, out var fixedAt))
            {
                registers[value] = fixedAt;
                continue;
            }

            var taken = new HashSet<byte>();
            if (clashes.TryGetValue(value, out var clashing))
                foreach (var other in clashing)
                    if (registers.TryGetValue(other, out var held))
                        taken.Add(held);

            byte? chosen = null;
            foreach (var candidate in pool)
                if (!taken.Contains(candidate))
                {
                    chosen = candidate;
                    break;
                }

            if (chosen is { } free)
                registers[value] = free;
            else
                cells[value] = next++;
        }

        return new ValueHomes<TValue> { Registers = registers, Cells = cells, CellsUsed = next };
    }

    /// <summary>
    /// Places the values of a schedule and reuses a register after its value's last read. Returns null when neither the
    /// file nor the band fits the method.
    /// </summary>
    public static ValueHomes<TValue>? PlaceOverSchedule<TValue>(
        IReadOnlyList<TValue> schedule,
        IReadOnlySet<TValue> holding,
        IReadOnlyDictionary<TValue, byte> pinned,
        IReadOnlyDictionary<TValue, int> lastUse,
        IReadOnlySet<TValue> clobbering,
        RegisterFileInfo file)
        where TValue : notnull
    {
        // The first run takes the whole pool. The second holds scratch registers back and spills to the band. It runs
        // only when the first leaves a value without a register.
        var first = Scan(schedule, holding, pinned, lastUse, clobbering, file, 0, false);
        if (first.BandExceeded) return null;
        if (first.Placed is { } fitted) return fitted;

        var second = Scan(schedule, holding, pinned, lastUse, clobbering, file, SpillReloadHeadroom, true);

        return second.BandExceeded ? null : second.Placed;
    }

    /// <summary>
    /// Places each value of a schedule in its own register in ascending order. Returns null when the file runs out.
    /// </summary>
    public static ValueHomes<TValue>? PlacePacked<TValue>(
        IReadOnlyList<TValue> schedule,
        IReadOnlySet<TValue> holding,
        IReadOnlyDictionary<TValue, byte> pinned,
        RegisterFileInfo file)
        where TValue : notnull
    {
        var pool = Pool(file);
        var registers = new Dictionary<TValue, byte>(pinned);
        var next = 0;

        foreach (var value in schedule)
        {
            if (pinned.ContainsKey(value)) continue;
            if (!holding.Contains(value)) continue;
            if (next >= pool.Count) return null;
            registers[value] = pool[next++];
        }

        return new ValueHomes<TValue> { Registers = registers };
    }

    private static List<byte> Pool(RegisterFileInfo file)
    {
        var start = file.SeededArguments is { } seeded ? Math.Max(seeded + 1, DefaultPoolStart) : 0;
        List<byte> pool = [];
        foreach (var register in file.Allocatable)
            if (register >= start && !file.Withheld.Contains(register))
                pool.Add(register);

        return pool;
    }

    private static ScanOutcome<TValue> Scan<TValue>(
        IReadOnlyList<TValue> schedule,
        IReadOnlySet<TValue> holding,
        IReadOnlyDictionary<TValue, byte> pinned,
        IReadOnlyDictionary<TValue, int> lastUse,
        IReadOnlySet<TValue> clobbering,
        RegisterFileInfo file,
        int headroom,
        bool allowSpill)
        where TValue : notnull
    {
        var registers = new Dictionary<TValue, byte>(pinned);
        var cells = new Dictionary<TValue, int>();
        var preserveCells = new Dictionary<TValue, int>();
        var preservedAt = new Dictionary<TValue, IReadOnlyList<TValue>>();
        var free = new SortedSet<int>(Pool(file).Select(static register => (int)register));
        var heldBy = new Dictionary<int, TValue>();
        var next = 0;

        for (var at = 0; at < schedule.Count; at++)
        {
            var value = schedule[at];
            Reclaim(at, lastUse, free, heldBy);

            if (clobbering.Contains(value))
            {
                // Saves every register value that is live past this point. This includes pinned values that never enter
                // the pool.
                List<TValue> parked = [];
                foreach (var owner in heldBy.Values.Concat(pinned.Keys))
                {
                    if (!lastUse.TryGetValue(owner, out var last) || last <= at) continue;
                    parked.Add(owner);
                    if (preserveCells.ContainsKey(owner)) continue;
                    if (next >= file.Cells) return new ScanOutcome<TValue>(null, true);
                    preserveCells[owner] = next++;
                }

                preservedAt[value] = parked;
            }

            if (pinned.ContainsKey(value)) continue;
            if (!holding.Contains(value)) continue;

            if (free.Count > headroom)
            {
                var register = free.Min;
                free.Remove(register);
                heldBy[register] = value;
                registers[value] = (byte)register;
            }
            else
            {
                if (!allowSpill) return new ScanOutcome<TValue>(null, false);
                if (next >= file.Cells) return new ScanOutcome<TValue>(null, true);
                cells[value] = next++;
            }
        }

        return new ScanOutcome<TValue>(
            new ValueHomes<TValue>
            {
                Registers = registers,
                Cells = cells,
                CellsUsed = next,
                PreserveCells = preserveCells,
                PreservedAt = preservedAt
            },
            false);
    }

    private static void Reclaim<TValue>(
        int position,
        IReadOnlyDictionary<TValue, int> lastUse,
        SortedSet<int> free,
        Dictionary<int, TValue> heldBy)
        where TValue : notnull
    {
        foreach (var (register, owner) in heldBy.ToArray())
        {
            var end = lastUse.TryGetValue(owner, out var read) ? read : -1;
            if (end >= position) continue;
            heldBy.Remove(register);
            free.Add(register);
        }
    }

    private readonly record struct ScanOutcome<TValue>(ValueHomes<TValue>? Placed, bool BandExceeded)
        where TValue : notnull;
}
