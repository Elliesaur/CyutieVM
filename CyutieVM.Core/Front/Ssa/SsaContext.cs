using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.ControlFlow;
using CyutieVM.Core.Values;

namespace CyutieVM.Core.Front.Ssa;

/// <summary>Minimal semi-pruned SSA over a method's locals and parameters.</summary>
internal sealed class SsaContext
{
    private readonly Dictionary<SsaValue, Value> _constants = [];

    private readonly HashSet<CilInstruction> _deadStores = [];

    private readonly HashSet<SsaValue> _deadValues = [];

    private readonly Dictionary<Block, ConvertedDiamond> _convertedDiamonds = [];

    private HashSet<SsaValue>? _selectedAcrossBlocks;

    private readonly Dictionary<CilInstruction, SsaValue> _definedBy = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<Block, IReadOnlyList<SsaPhi>> _phisByHeader;
    private readonly List<SsaPhi> _phis;
    private Dictionary<SsaValue, IReadOnlyList<SsaPhi>> _phisReading;
    private readonly IReadOnlyDictionary<SsaValue, IReadOnlyList<CilInstruction>> _uses;

    internal SsaContext(
        IReadOnlyList<SsaValue> definitions,
        IReadOnlyList<SsaPhi> phis,
        IReadOnlyDictionary<CilInstruction, SsaValue> reaching,
        IReadOnlyDictionary<SsaValue, IReadOnlyList<CilInstruction>> uses,
        IReadOnlyDictionary<Block, IReadOnlyList<SsaPhi>> phisByHeader,
        IReadOnlySet<object> addressTakenSlots)
    {
        Definitions = definitions;
        _phis = [.. phis];
        ReachingDefinitions = reaching;
        _uses = uses;
        _phisByHeader = new Dictionary<Block, IReadOnlyList<SsaPhi>>(phisByHeader);
        _phisReading = IndexPhisReading(_phis);
        AddressTakenSlots = addressTakenSlots;
    }

    /// <summary>
    ///     Gets every local or parameter whose address the method takes as the
    ///     <see cref="AsmResolver.DotNet.Code.Cil.CilLocalVariable" /> or
    ///     <see cref="AsmResolver.DotNet.Collections.Parameter" /> in the operand.
    /// </summary>
    public IReadOnlySet<object> AddressTakenSlots { get; }

    public IReadOnlyList<SsaValue> Definitions { get; }

    /// <summary>Gets the version each <c>stloc</c> or <c>starg</c> instruction defines.</summary>
    public IReadOnlyDictionary<CilInstruction, SsaValue> DefinedBy
    {
        get => _definedBy;
        init => _definedBy = new Dictionary<CilInstruction, SsaValue>(value, ReferenceEqualityComparer.Instance);
    }

    public IReadOnlyList<SsaPhi> Phis => _phis;

    /// <summary>Gets the reaching definition of each instruction that reads an SSA value.</summary>
    public IReadOnlyDictionary<CilInstruction, SsaValue> ReachingDefinitions { get; }

    public IReadOnlyCollection<ConvertedDiamond> ConvertedDiamonds => _convertedDiamonds.Values;

    public Block DefBlock(SsaValue value)
    {
        return value.DefBlock;
    }

    public IReadOnlyList<CilInstruction> Uses(SsaValue value)
    {
        return _uses.TryGetValue(value, out var u) ? u : [];
    }

    /// <summary>Determines whether an instruction reads <paramref name="value" /> directly or through merges.</summary>
    public bool IsRead(SsaValue value)
    {
        HashSet<SsaValue> reached = [value];
        Queue<SsaValue> pending = new([value]);
        while (pending.TryDequeue(out var next))
        {
            if (Uses(next).Count > 0) return true;

            foreach (var phi in Phis)
                if (!IsDead(phi.Result)
                    && phi.Sources.Any(source => source.Incoming == next)
                    && reached.Add(phi.Result))
                    pending.Enqueue(phi.Result);
        }

        return false;
    }

    public IReadOnlyList<SsaPhi> PhisAt(Block header)
    {
        return _phisByHeader.TryGetValue(header, out var p) ? p : [];
    }

    public IReadOnlyList<SsaPhi> PhisReading(SsaValue value)
    {
        return _phisReading.TryGetValue(value, out var p) ? p : [];
    }

    /// <summary>Returns <c>null</c> when a use is not an SSA use and otherwise its reaching definition.</summary>
    public SsaValue? ReachingDefinition(CilInstruction use)
    {
        return ReachingDefinitions.GetValueOrDefault(use);
    }

    public SsaValue? Entering(Block block, SsaVariable variable, BlockDominators dominators)
    {
        foreach (var phi in PhisAt(block))
            if (phi.Variable == variable)
                return phi.Result;

        if (ReferenceEquals(block, dominators.Root))
            return Definitions.FirstOrDefault(value => value.IsEntry && value.Variable == variable);

        // Ids are assigned in execution order within a block. The widest is the version the block leaves.
        for (var at = dominators.ImmediateDominator(block);; at = dominators.ImmediateDominator(at))
        {
            var left = Definitions
                .Where(value => ReferenceEquals(value.DefBlock, at) && value.Variable == variable)
                .MaxBy(value => value.Id);
            if (left is not null || ReferenceEquals(at, dominators.Root))
                return left;
        }
    }

    public void RecordConvertedDiamond(
        ConvertedDiamond diamond, IReadOnlyList<SsaPhi> removed, IReadOnlyList<Block> arms)
    {
        foreach (var value in Definitions)
            if (arms.Contains(value.DefBlock))
                value.Redefine(diamond.Head, value.Kind);

        foreach (var selected in diamond.Phis)
        {
            selected.Result.Redefine(diamond.Head, SsaDefKind.Assignment);
            _definedBy[selected.Store] = selected.Result;
        }

        foreach (var phi in removed)
        {
            _phis.Remove(phi);
            _phisByHeader[phi.Header] = [.. PhisAt(phi.Header).Where(other => !ReferenceEquals(other, phi))];
        }

        _phisReading = IndexPhisReading(_phis);

        List<SelectedPhi> held = [];
        foreach (var block in arms.Prepend(diamond.Head))
        {
            if (_convertedDiamonds.Remove(block, out var earlier))
                held.AddRange(earlier.Phis);
        }

        _convertedDiamonds[diamond.Head] = new ConvertedDiamond(diamond.Head, [.. held, .. diamond.Phis]);
        _selectedAcrossBlocks = null;
    }

    /// <summary>Drops the merges of removed blocks and the sources of removed edges.</summary>
    /// <returns><c>true</c> if there was anything to drop.</returns>
    public bool Prune(IReadOnlySet<Block> live, Func<Block, Block, bool> hasEdge)
    {
        var changed = _phis.RemoveAll(phi => !live.Contains(phi.Header)) > 0;
        foreach (var header in _phisByHeader.Keys.Where(header => !live.Contains(header)).ToList())
            _phisByHeader.Remove(header);

        foreach (var phi in _phis)
            changed |= phi.KeepSources(pred => live.Contains(pred) && hasEdge(pred, phi.Header));

        if (changed) _phisReading = IndexPhisReading(_phis);

        return changed;
    }

    public void RecordMerge(Block head, Block next)
    {
        foreach (var value in Definitions)
            if (ReferenceEquals(value.DefBlock, next))
                value.Redefine(head, value.Kind);

        foreach (var phi in _phis)
            phi.Redirect(next, head);

        if (_convertedDiamonds.Remove(next, out var earlier))
        {
            var held = _convertedDiamonds.GetValueOrDefault(head)?.Phis ?? [];
            _convertedDiamonds[head] = new ConvertedDiamond(head, [.. held, .. earlier.Phis]);
        }

        _selectedAcrossBlocks = null;
    }

    /// <summary>Determines whether a select reads <paramref name="value" /> outside its defining block.</summary>
    public bool IsSelectedAcrossBlocks(SsaValue value)
    {
        if (_selectedAcrossBlocks is null)
        {
            HashSet<SsaValue> across = [];
            foreach (var converted in _convertedDiamonds.Values)
            foreach (var selected in converted.Phis)
            foreach (var read in new[] { selected.WhenTaken, selected.WhenFallingThrough })
                if (!ReferenceEquals(read.DefBlock, converted.Head))
                    across.Add(read);

            _selectedAcrossBlocks = across;
        }

        return _selectedAcrossBlocks.Contains(value);
    }

    public ConvertedDiamond? ConvertedDiamondAt(Block head)
    {
        return _convertedDiamonds.GetValueOrDefault(head);
    }

    public void SetConstant(SsaValue value, Value constant)
    {
        _constants[value] = constant;
    }

    public bool TryGetConstant(SsaValue value, out Value constant)
    {
        return _constants.TryGetValue(value, out constant);
    }

    public void MarkDead(SsaValue value)
    {
        _deadValues.Add(value);
    }

    public bool IsDead(SsaValue value)
    {
        return _deadValues.Contains(value);
    }

    public void MarkDeadStore(CilInstruction store)
    {
        _deadStores.Add(store);
    }

    public bool IsDeadStore(CilInstruction store)
    {
        return _deadStores.Contains(store);
    }

    private static Dictionary<SsaValue, IReadOnlyList<SsaPhi>> IndexPhisReading(IReadOnlyList<SsaPhi> phis)
    {
        Dictionary<SsaValue, List<SsaPhi>> reading = [];
        foreach (var phi in phis)
        foreach (var (_, incoming) in phi.Sources)
        {
            if (!reading.TryGetValue(incoming, out var list))
                reading[incoming] = list = [];
            if (!list.Contains(phi))
                list.Add(phi);
        }

        return reading.ToDictionary(pair => pair.Key, pair => (IReadOnlyList<SsaPhi>)pair.Value);
    }
}
