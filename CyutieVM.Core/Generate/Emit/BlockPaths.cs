using CyutieVM.Core.Crypto.Primitives;
using CyutieVM.Core.Generate.Emit.Keys;
using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Generate.Emit;

/// <summary>
/// Chooses the blocks of one program whose decode reads a path cell and writes the cell on each edge into them.
/// </summary>
internal sealed class BlockPaths
{
    /// <summary>The maximum number of operations that may send control to a chosen block.</summary>
    public const int MostPredecessors = 4;

    private const string FromHost = "entered from the host";
    private const string AfterFault = "a fault or an unwind lands at it";
    private const string AfterLeave = "a leave falls through to it";
    private const string InLoop = "it is in a loop";
    private const string Unreached = "no operation of the program reaches it";
    private const string TooMany = "more than four operations reach it";
    private const string NotChosen = "not chosen";
    private const ulong Share = 2;
    private const ulong RepeatedShare = 4;
    private const ulong LoopShare = 3;

    private readonly ApiState _cell;
    private readonly KeyWords _keys;
    private readonly int _ordinal;
    private readonly Dictionary<(int Pred, int Dest), ulong> _writes = [];
    private readonly Dictionary<int, ulong> _returns = [];
    private readonly Dictionary<int, IReadOnlyList<long>> _accepts = [];
    private readonly Dictionary<string, int> _plain = [];

    private BlockPaths(ApiState cell, KeyWords keys, int ordinal)
    {
        _cell = cell;
        _keys = keys;
        _ordinal = ordinal;
    }

    public int Chosen => _accepts.Count;

    /// <summary>Gets the number of plain blocks for each reason.</summary>
    public IReadOnlyDictionary<string, int> Plain => _plain;

    /// <summary>Chooses the blocks of a program. A reason that applies to the whole program chooses none.</summary>
    public static BlockPaths Of(
        MeaningProgram program,
        IReadOnlyList<int> starts,
        ApiState cell,
        KeyWords keys,
        IReadOnlyList<int> depths,
        bool repeated,
        ulong seed,
        ulong domain,
        string? excluded)
    {
        var paths = new BlockPaths(cell, keys, (int)(new WordStream(seed, domain).Next() % KeyWords.Offered));
        if (excluded is not null)
        {
            for (var held = 0; held < starts.Count; held++) paths.Plainly(excluded);

            return paths;
        }

        var begun = starts.ToHashSet();
        var landed = Landed(program);
        Dictionary<int, List<int>> reaching = [];
        HashSet<int> left = [];
        Dictionary<int, int> returning = [];
        for (var at = 0; at < program.Operations.Count; at++)
        {
            var operation = program.Operations[at];
            var successors = operation.Control.Successors;
            foreach (var (destination, _, _) in successors)
                AddEdge(reaching, at, destination);

            var returns = operation.Effect is MeaningEffect.Invoke;
            if (returns && begun.Contains(at + 1)) returning[at + 1] = at;
            if (operation.Effect is MeaningEffect.Leave && begun.Contains(at + 1)) left.Add(at + 1);

            var falls = operation.Effect is not (MeaningEffect.Return or MeaningEffect.Raise)
                        && (successors.Count == 0 || successors[^1].Condition is not null);

            if (falls && !returns && begun.Contains(at + 1))
                AddEdge(reaching, at, at + 1);
        }

        foreach (var start in starts)
        {
            if (start == 0)
            {
                paths.Plainly(FromHost);
            }
            else if (landed.Contains(start) || program.Operations[start].Effect is MeaningEffect.Accept
                         or MeaningEffect.Enter)
            {
                paths.Plainly(AfterFault);
            }
            else if (left.Contains(start))
            {
                paths.Plainly(AfterLeave);
            }
            else if (!reaching.ContainsKey(start) && !returning.ContainsKey(start))
            {
                paths.Plainly(Unreached);
            }
            else if (Reaching(reaching, start).Count + (returning.ContainsKey(start) ? 1 : 0) > MostPredecessors)
            {
                paths.Plainly(TooMany);
            }
            else if (depths[start] > 0 && Reaching(reaching, start).Any(pred => Lands(program.Operations[pred])))
            {
                paths.Plainly(InLoop);
            }
            else
            {
                var own = new WordStream(seed, SeededRandom.Hash(domain, unchecked((ulong)start)));
                var share = depths[start] > 0 ? LoopShare : repeated ? RepeatedShare : Share;
                if (own.Next() % share != 0)
                    paths.Plainly(NotChosen);
                else
                    paths.Choose(
                        start,
                        Reaching(reaching, start),
                        returning.TryGetValue(start, out var invoke) ? invoke : null,
                        own);
            }
        }

        return paths;
    }

    /// <summary>Returns whether the return of an invocation lands at a chosen block.</summary>
    public bool Returns(int invoke)
    {
        return _returns.ContainsKey(invoke);
    }

    public bool Writes(int pred, int dest)
    {
        return _writes.ContainsKey((pred, dest));
    }

    public void Write(IEngineTarget target, int pred, int dest)
    {
        target.Write(_cell, Keyed(target, _writes[(pred, dest)]));
    }

    /// <summary>
    /// Writes the cell that the return of an invocation accepts into the slot for the depth the invocation runs at.
    /// </summary>
    public void WriteReturn(IEngineTarget target, ApiState slots, MeaningValue depth, int invoke)
    {
        target.Write(slots, Keyed(target, _returns[invoke]), depth);
    }

    /// <summary>
    /// Reads the cell. Returns the values each chosen block accepts or <c>null</c> if there are none.
    /// </summary>
    public PathedArms? Armed(IEngineTarget target, IEnumerable<(long Number, int Start)> blocks)
    {
        Dictionary<long, IReadOnlyList<long>> accepted = [];
        foreach (var (number, start) in blocks)
            if (_accepts.TryGetValue(start, out var cells))
                accepted[number] = cells;

        return accepted.Count == 0 ? null : new PathedArms(target.Read(_cell), accepted);
    }

    private static List<int> Reaching(Dictionary<int, List<int>> reaching, int start)
    {
        return reaching.TryGetValue(start, out var preds) ? preds : [];
    }

    private static HashSet<int> Landed(MeaningProgram program)
    {
        HashSet<int> landed = [];
        foreach (var region in program.Regions)
        {
            landed.Add(region.Receiver);
            if (region.Pending is { } owes) landed.Add(owes);
            if (region.Filter is { } filter) landed.Add(filter);
        }

        foreach (var operation in program.Operations)
            if (operation.Handler is { } handler)
                landed.Add(handler);

        return landed;
    }

    private static void AddEdge(Dictionary<int, List<int>> reaching, int pred, int dest)
    {
        if (!reaching.TryGetValue(dest, out var preds)) reaching[dest] = preds = [];

        if (!preds.Contains(pred)) preds.Add(pred);
    }

    private void Plainly(string reason)
    {
        _plain[reason] = _plain.TryGetValue(reason, out var already) ? already + 1 : 1;
    }

    private MeaningValue Keyed(IEngineTarget target, ulong literal)
    {
        var believed = _keys.Meant(_ordinal);
        var key = _keys.Read(target, _ordinal);

        return target.Compute(
            MeaningEffect.Xor,
            WordMasks.Word,
            [key, target.Constant(WordMasks.Word, unchecked((long)(literal ^ believed)))]);
    }

    private void Choose(int start, List<int> preds, int? invoke, WordStream words)
    {
        HashSet<ulong> seen = [];
        List<long> cells = [];
        foreach (var pred in preds)
        {
            var cell = words.Next();
            while (!seen.Add(cell)) cell = words.Next();

            _writes[(pred, start)] = cell;
            cells.Add(unchecked((long)cell));
        }

        if (invoke is { } call)
        {
            var cell = words.Next();
            while (!seen.Add(cell)) cell = words.Next();

            _returns[call] = cell;
            cells.Add(unchecked((long)cell));
        }

        _accepts[start] = cells;
    }

    private static bool Lands(MeaningOp operation)
    {
        return operation.Effect is MeaningEffect.Leave or MeaningEffect.Invoke or MeaningEffect.Raise;
    }
}
