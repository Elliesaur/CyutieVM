using System.Diagnostics.CodeAnalysis;
using CyutieVM.Core.Compile.Calls;
using CyutieVM.Core.Front.ControlFlow;
using CyutieVM.Core.Front.Ssa;

namespace CyutieVM.Core.Select.Registers;

/// <summary>
///     Describes where each live SSA value of a method lives. Spill slots are offsets from
///     <see cref="CallConvention.SpillBaseOffset" />.
/// </summary>
internal sealed class GlobalRegisterAllocation
{
    private static readonly IReadOnlySet<SsaValue> EmptySet = new HashSet<SsaValue>();

    private readonly IReadOnlyDictionary<Block, IReadOnlySet<SsaValue>> _liveIn;
    private readonly IReadOnlyDictionary<Block, IReadOnlySet<SsaValue>> _liveOut;
    private readonly IReadOnlyDictionary<SsaValue, IReadOnlySet<SsaValue>> _clashes;

    [SetsRequiredMembers]
    internal GlobalRegisterAllocation(
        IReadOnlyDictionary<SsaValue, byte> registers,
        IReadOnlyDictionary<SsaValue, int> spillSlots,
        int phiCopyTempSlotCount,
        int phiCopyTempBaseSlot,
        IReadOnlyDictionary<Block, IReadOnlySet<SsaValue>> liveIn,
        IReadOnlyDictionary<Block, IReadOnlySet<SsaValue>> liveOut,
        IReadOnlyList<int>? parameterSlots,
        IReadOnlyDictionary<SsaValue, IReadOnlySet<SsaValue>>? clashes = null)
    {
        ParameterSlots = parameterSlots;
        Registers = registers;
        SpillSlots = spillSlots;
        PhiCopyTempSlotCount = phiCopyTempSlotCount;
        PhiCopyTempBaseSlot = phiCopyTempBaseSlot;
        _liveIn = liveIn;
        _liveOut = liveOut;
        _clashes = clashes ?? new Dictionary<SsaValue, IReadOnlySet<SsaValue>>();
    }

    /// <summary>
    ///     Gets the flat calling convention slot of each declared parameter. It is <c>null</c> when each index is
    ///     already the slot.
    /// </summary>
    public IReadOnlyList<int>? ParameterSlots { get; }

    public required IReadOnlyDictionary<SsaValue, byte> Registers { get; init; }

    public required IReadOnlyDictionary<SsaValue, int> SpillSlots { get; init; }

    /// <summary>Gets the number of temp slots reserved directly above the spilled values.</summary>
    public required int PhiCopyTempSlotCount { get; init; }

    /// <summary>Gets the first temp slot. It is one past the last spilled value.</summary>
    public required int PhiCopyTempBaseSlot { get; init; }

    /// <summary>Determines whether two values are live at the same time.</summary>
    public bool Clash(SsaValue one, SsaValue other)
    {
        return _clashes.TryGetValue(one, out var clashing) && clashing.Contains(other);
    }

    public IReadOnlySet<SsaValue> LiveIn(Block block)
    {
        return _liveIn.TryGetValue(block, out var s) ? s : EmptySet;
    }

    /// <summary>
    ///     Gets the values live on exit from <paramref name="block" /> and those it passes to successor phis.
    /// </summary>
    public IReadOnlySet<SsaValue> LiveOut(Block block)
    {
        return _liveOut.TryGetValue(block, out var s) ? s : EmptySet;
    }

    /// <summary>Creates a copy that puts each given value in its frame slot.</summary>
    internal GlobalRegisterAllocation WithForcedSlots(IReadOnlyDictionary<SsaValue, int> forcedSlots)
    {
        if (forcedSlots.Count == 0)
            return this;

        var registers = new Dictionary<SsaValue, byte>();
        foreach (var (v, r) in Registers)
            if (!forcedSlots.ContainsKey(v))
                registers[v] = r;

        var slots = new Dictionary<SsaValue, int>(SpillSlots);
        foreach (var (v, slot) in forcedSlots)
            slots[v] = slot;

        return new GlobalRegisterAllocation(
            registers, slots, PhiCopyTempSlotCount, PhiCopyTempBaseSlot, _liveIn, _liveOut, ParameterSlots, _clashes);
    }

    public int PhiCopyTempSlot(int tempIndex)
    {
        if (tempIndex < 0 || tempIndex >= PhiCopyTempSlotCount)
            throw new ArgumentOutOfRangeException(nameof(tempIndex), tempIndex,
                $"temp index must be in [0, {PhiCopyTempSlotCount}).");
        return PhiCopyTempBaseSlot + tempIndex;
    }
}
