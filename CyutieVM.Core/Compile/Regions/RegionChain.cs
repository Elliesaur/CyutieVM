using CyutieVM.Core.Select;
using CyutieVM.Core.Vm;

using CyutieVM.Core.Compile.Describing;

namespace CyutieVM.Core.Compile.Regions;

/// <summary>Decides which regions may chain their decode key from the region run just before.</summary>
internal sealed class RegionChain
{
    private const int NoPredecessor = -1;

    private const int Resets = -2;

    private const int OutsideProgram = -3;

    private readonly int[] _predecessors;

    private RegionChain(int[] predecessors)
    {
        _predecessors = predecessors;
    }

    public int Count => _predecessors.Length;

    public int? PredecessorOf(int region)
    {
        if (region < 0 || region >= _predecessors.Length)
            throw new ArgumentOutOfRangeException(nameof(region), "No region has that index.");

        return _predecessors[region] >= 0 ? _predecessors[region] : null;
    }

    public ulong[] RollingKeys(ulong buildSeed)
    {
        var keys = new ulong[_predecessors.Length];
        var known = new bool[_predecessors.Length];
        List<int> chain = [];

        for (var region = 0; region < _predecessors.Length; region++)
        {
            if (known[region]) continue;

            chain.Clear();
            var node = region;
            while (!known[node] && _predecessors[node] >= 0)
            {
                chain.Add(node);
                node = _predecessors[node];
            }

            if (!known[node])
            {
                keys[node] = DispatchStateDescription.RegionKey(buildSeed, node);
                known[node] = true;
            }

            for (var step = chain.Count - 1; step >= 0; step--)
            {
                keys[chain[step]] = DispatchStateDescription.Advance(keys[node], buildSeed);
                known[chain[step]] = true;
                node = chain[step];
            }
        }

        return keys;
    }

    /// <summary>Gets which regions may be stored again under a fresh key once they are read.</summary>
    public bool[] Renewable()
    {
        var renewable = new bool[_predecessors.Length];
        for (var region = 0; region < _predecessors.Length; region++)
            renewable[region] = _predecessors[region] < 0;

        foreach (var predecessor in _predecessors)
            if (predecessor >= 0)
                renewable[predecessor] = false;

        return renewable;
    }

    public bool[] ChainFlags()
    {
        var chained = new bool[_predecessors.Length];
        for (var region = 0; region < _predecessors.Length; region++)
            chained[region] = _predecessors[region] >= 0;

        return chained;
    }

    public static RegionChain Derive(
        IReadOnlyList<Instruction> code,
        IReadOnlyList<int> regionStarts,
        IReadOnlyList<int> indirectEntryPoints,
        int entryPoint,
        RegisterLayout registers,
        IReadOnlyCollection<int>? alwaysTaken = null)
    {
        if (regionStarts.Count == 0 || regionStarts[0] != 0)
            throw new ArgumentException(
                "A program's regions cover it from the first instruction on.", nameof(regionStarts));

        var regionOf = GetAddressRegions(code.Count, regionStarts);
        var landed = JumpTargetsOnly(code, regionStarts, indirectEntryPoints, entryPoint);
        var transfers = alwaysTaken is null
            ? null
            : new HashSet<int>(alwaysTaken);
        var reachable = RegionsControlCanReach(
            code, regionStarts, regionOf, landed, indirectEntryPoints, entryPoint, registers, transfers);

        var predecessors = new int[regionStarts.Count];
        Array.Fill(predecessors, NoPredecessor);
        Record(predecessors, regionOf, entryPoint, OutsideProgram);

        List<int> jumpingIndirectly = [];
        for (var region = 0; region < regionStarts.Count; region++)
        {
            if (!reachable[region]) continue;

            foreach (var address in AddressesReachedFrom(code, regionStarts, landed, region, registers, transfers))
                Record(predecessors, regionOf, address, region);

            if (JumpsIndirectly(code, regionStarts, region)) jumpingIndirectly.Add(region);
        }

        // A region reached from two others resets whichever they are. Two regions besides the entry's own are enough to
        // record for each indirect entry.
        foreach (var target in indirectEntryPoints)
        {
            if (target < 0 || target >= regionOf.Length) continue;

            var recorded = 0;
            foreach (var region in jumpingIndirectly)
            {
                if (region == regionOf[target]) continue;

                Record(predecessors, regionOf, target, region);
                if (++recorded == 2) break;
            }
        }

        BreakCycles(predecessors);
        return new RegionChain(predecessors);
    }

    private static bool[] RegionsControlCanReach(
        IReadOnlyList<Instruction> code,
        IReadOnlyList<int> regionStarts,
        int[] regionOf,
        bool[] landed,
        IReadOnlyList<int> indirectEntryPoints,
        int entryPoint,
        RegisterLayout registers,
        HashSet<int>? alwaysTaken)
    {
        var reachable = new bool[regionStarts.Count];
        if (entryPoint < 0 || entryPoint >= regionOf.Length) return reachable;

        Queue<int> pending = new();
        reachable[regionOf[entryPoint]] = true;
        pending.Enqueue(regionOf[entryPoint]);

        void Visit(int address)
        {
            if (address < 0 || address >= regionOf.Length) return;

            var reached = regionOf[address];
            if (reachable[reached]) return;

            reachable[reached] = true;
            pending.Enqueue(reached);
        }

        // Every indirect jump reaches every indirect entry. The entries only have to be reached from the first one.
        var entriesReached = false;
        while (pending.Count > 0)
        {
            var region = pending.Dequeue();
            foreach (var address in AddressesReachedFrom(code, regionStarts, landed, region, registers, alwaysTaken))
                Visit(address);

            if (entriesReached || !JumpsIndirectly(code, regionStarts, region)) continue;

            entriesReached = true;
            foreach (var target in indirectEntryPoints) Visit(target);
        }

        return reachable;
    }

    private static IEnumerable<int> AddressesReachedFrom(
        IReadOnlyList<Instruction> code,
        IReadOnlyList<int> regionStarts,
        bool[] landed,
        int region,
        RegisterLayout registers,
        HashSet<int>? alwaysTaken)
    {
        var end = region + 1 < regionStarts.Count ? regionStarts[region + 1] : code.Count;
        for (var address = regionStarts[region]; address < end; address++)
        {
            var instruction = code[address];
            if (Isa.SenseOf(instruction) is null)
            {
                yield return address + 1;
                continue;
            }

            if (!instruction.Dst.IsIndirect) yield return instruction.Dst.Offset;

            if (!IsUnconditional(code, address, landed, registers, alwaysTaken)) yield return address + 1;
        }
    }

    private static bool JumpsIndirectly(IReadOnlyList<Instruction> code, IReadOnlyList<int> regionStarts, int region)
    {
        var end = region + 1 < regionStarts.Count ? regionStarts[region + 1] : code.Count;
        for (var address = regionStarts[region]; address < end; address++)
            if (Isa.SenseOf(code[address]) is not null && code[address].Dst.IsIndirect)
                return true;

        return false;
    }

    private static int[] GetAddressRegions(int length, IReadOnlyList<int> regionStarts)
    {
        var regionOf = new int[length];
        for (var region = 0; region < regionStarts.Count; region++)
        {
            var end = region + 1 < regionStarts.Count ? regionStarts[region + 1] : length;
            for (var address = regionStarts[region]; address < end && address < length; address++)
                regionOf[address] = region;
        }

        return regionOf;
    }

    private static bool[] JumpTargetsOnly(
        IReadOnlyList<Instruction> code,
        IReadOnlyList<int> regionStarts,
        IReadOnlyList<int> indirectEntryPoints,
        int entryPoint)
    {
        var landed = new bool[code.Count];
        Mark(landed, entryPoint);
        foreach (var start in regionStarts) Mark(landed, start);
        foreach (var target in indirectEntryPoints) Mark(landed, target);

        foreach (var instruction in code)
            if (Isa.SenseOf(instruction) is not null && !instruction.Dst.IsIndirect)
                Mark(landed, instruction.Dst.Offset);

        return landed;
    }

    private static void Mark(bool[] landed, int address)
    {
        if (address >= 0 && address < landed.Length) landed[address] = true;
    }

    private static bool IsUnconditional(
        IReadOnlyList<Instruction> code,
        int address,
        bool[] landed,
        RegisterLayout registers,
        HashSet<int>? alwaysTaken)
    {
        if (address == 0 || landed[address]) return false;
        if (alwaysTaken is { } transfers) return transfers.Contains(address);

        return UnconditionalJump.AlwaysTaken(code[address - 1], code[address], registers.Zero);
    }

    private static void Record(int[] predecessors, int[] regionOf, int address, int from)
    {
        if (address < 0 || address >= regionOf.Length) return;

        var to = regionOf[address];
        if (to == from) return;

        predecessors[to] = predecessors[to] switch
        {
            NoPredecessor => from,
            var recorded when recorded == from => recorded,
            _ => Resets
        };
    }

    private static void BreakCycles(int[] predecessors)
    {
        const byte Unvisited = 0;
        const byte OnThisWalk = 1;
        const byte Settled = 2;

        var state = new byte[predecessors.Length];
        List<int> walk = [];

        for (var region = 0; region < predecessors.Length; region++)
        {
            if (state[region] != Unvisited) continue;

            walk.Clear();
            var node = region;
            while (node >= 0 && state[node] == Unvisited)
            {
                state[node] = OnThisWalk;
                walk.Add(node);
                node = predecessors[node];
            }

            if (node >= 0 && state[node] == OnThisWalk) predecessors[node] = Resets;
            foreach (var settled in walk) state[settled] = Settled;
        }
    }
}
