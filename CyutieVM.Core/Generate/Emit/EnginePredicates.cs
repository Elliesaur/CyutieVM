using AsmResolver.PE.DotNet.Cil;
using AsmResolver.DotNet;
using CyutieVM.Core.Generate.Emit.Keys;

namespace CyutieVM.Core.Generate.Emit;

/// <summary>
/// Describes what an emitted engine offers a predicate to read and how many edges each kind of predicate guards.
/// </summary>
internal sealed class EnginePredicates
{
    private readonly int[] _edges = new int[Enum.GetValues<PredicateKind>().Length];

    public EnginePredicates(KeyWords? words, EngineInvariants invariants)
    {
        Words = words;
        Invariants = invariants;
    }

    public KeyWords? Words { get; }

    /// <summary>
    /// Gets the instructions written for store site relations. Hardening passes must not rewrite them.
    /// </summary>
    public IReadOnlySet<CilInstruction> Related { get; init; } = new HashSet<CilInstruction>();

    /// <summary>Gets the routines a site reaches the store through. They are never inlined.</summary>
    public IReadOnlySet<MethodDefinition> NoInline { get; init; } = new HashSet<MethodDefinition>();

    /// <summary>Gets every instruction that loads a number one of the program's own operands states.</summary>
    public IReadOnlySet<CilInstruction> StatedLoads { get; init; } = new HashSet<CilInstruction>();

    /// <summary>
    ///     Gets the instructions of <see cref="StatedLoads" /> whose number the program only computes with.
    /// </summary>
    public IReadOnlySet<CilInstruction> NumberLoads { get; init; } = new HashSet<CilInstruction>();

    /// <summary>
    ///     Gets the routines that hold only program operations run once for each host entry. The loop that calls them
    ///     belongs to the engine's walk.
    /// </summary>
    public IReadOnlySet<MethodDefinition> OutsideLoops { get; init; } = new HashSet<MethodDefinition>();

    public ImageReading? Reading { get; init; }

    /// <summary>Gets the routines no other reaches. The emission drops them after the shaping.</summary>
    public IReadOnlySet<MethodDefinition> Unreached { get; init; } = new HashSet<MethodDefinition>();

    /// <summary>Gets whether the engine runs its calls as tail calls. No region may surround them.</summary>
    public bool PreservesTailCalls { get; init; }

    public EngineInvariants Invariants { get; }

    public void Count(PredicateKind kind, int edges)
    {
        _edges[(int)kind] += edges;
    }

    public int Edges(PredicateKind kind)
    {
        return _edges[(int)kind];
    }

    /// <summary>Writes a predicate over cells and locations that a body with no local of its own can use.</summary>
    public (PredicateKind Kind, List<CilInstruction> Test)? Direct(MethodDefinition method, Random draw)
    {
        if (Invariants.Test(method, draw) is { } invariant) return (PredicateKind.Invariant, invariant);
        if (Words is null || !Words.Allows(method)) return null;

        var live = Words;
        var kind = live.Moves ? draw.Next(2) : 0;
        if (kind == 1)
        {
            var pair = live.Pair(draw);
            List<CilInstruction> related = live.Load(method, pair.First);
            pair.Relation.Write(related);
            related.AddRange(live.Load(method, pair.Second));
            related.Add(new CilInstruction(CilOpCodes.Ceq));

            return (PredicateKind.Correlated, related);
        }

        var first = live.Draw(draw);
        KeyWord second;
        do
        {
            second = live.Draw(draw);
        } while (second.Ordinal == first.Ordinal);

        List<CilInstruction> truth = live.Load(method, first.Ordinal);
        truth.AddRange(live.Load(method, second.Ordinal));
        truth.Add(new CilInstruction(CilOpCodes.Xor));
        truth.Add(new CilInstruction(CilOpCodes.Ldc_I8, unchecked((long)(first.Value ^ second.Value))));
        truth.Add(new CilInstruction(CilOpCodes.Ceq));

        return (PredicateKind.KeyWord, truth);
    }
}
