using System.Buffers.Binary;
using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Compile.Injection;
using CyutieVM.Core.Compile.Injection.Extensions;
using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Emit.Analysis;

namespace CyutieVM.Core.Compile.Shaping.Engine;

/// <summary>
///     Writes a share of the always taken edges of an emitted engine behind a predicate that only a run can decide.
/// </summary>
internal sealed class EngineEdgeHardener : IProtectionStage
{
    private const string Purpose = "engine-edges/v1";

    /// <summary>
    ///     The fewest instructions a body reached by a loop must have for its entry to absorb the reads of a key value.
    /// </summary>
    internal const int MinBodySize = 300;

    private const int MostEdges = 1;

    private static readonly MbaOp[] Operators = [MbaOp.Add, MbaOp.Subtract, MbaOp.Xor, MbaOp.And, MbaOp.Or];

    private readonly EngineHardening _hardening;
    private readonly EnginePredicates? _predicates;
    private readonly HashSet<CilInstruction> _hardenedJumps = new(ReferenceEqualityComparer.Instance);
    private IReadOnlySet<MethodDefinition> _hot = new HashSet<MethodDefinition>();
    private int _runs;

    public EngineEdgeHardener(EngineHardening hardening, EnginePredicates? predicates)
    {
        _hardening = hardening;
        _predicates = predicates;
    }

    public string Name => "engine opaque edges";

    public IReadOnlyList<TypeDefinition> Run(IReadOnlyList<TypeDefinition> injected, RuntimeShaping shaping)
    {
        if (_hardening.OpaqueEdges < 1) return injected;

        var draw = new Random(
            BinaryPrimitives.ReadInt32LittleEndian(shaping.Keys.Subkey($"{Purpose}:{_runs++}", 4)));

        var methods = injected.Methods();
        _hot = _predicates is null ? HotBodies.Find(methods) : HotBodies.Find(methods, _predicates.OutsideLoops);
        _predicates?.Invariants.FindEarlyBodies(injected);

        foreach (var method in methods) Harden(method, draw);

        return injected;
    }

    internal static bool CanAffordReads(
        IReadOnlySet<MethodDefinition> hot, IReadOnlySet<CilInstruction> related, MethodDefinition method,
        CilMethodBody body)
    {
        if (!hot.Contains(method)) return true;

        var own = 0;
        foreach (var instruction in body.Instructions)
            if (!related.Contains(instruction) && ++own >= MinBodySize)
                return true;

        return false;
    }

    private IReadOnlySet<CilInstruction> Related()
    {
        return _predicates?.Related ?? new HashSet<CilInstruction>();
    }

    private void Harden(MethodDefinition method, Random draw)
    {
        if (method.CilMethodBody is not { } body || body.ExceptionHandlers.Count > 0) return;
        if (body.Instructions.Count > EngineBodies.Largest) return;
        if (BodyEdit.Open(method) is not { } edit) return;

        var code = body.Instructions;
        var reading = edit.Reading;
        var sources = new ValueSources(method, body);
        var identities = _hardening.Foldable.IdentityPredicates && sources.Any;
        var words = new BodyKeyWords(method, CanAffordReads(_hot, Related(), method, body) ? _predicates?.Words : null, edit);
        var held = _predicates is not null && _predicates.Invariants.Offers(method);
        List<int> edges = [];
        if (identities || words.Reads || held)
            for (var at = 0; at < code.Count; at++)
                if (code[at].OpCode.Code is CilCode.Br && code[at].Operand is ICilLabel
                    && reading.Reaches(at) && reading.DepthBefore(at) == 0
                    && !_hardenedJumps.Contains(code[at]) && draw.Next(100) < _hardening.OpaqueEdges)
                    edges.Add(at);

        if (edges.Count > MostEdges) edges = PickSites(edges, MostEdges, draw);

        Dictionary<int, IReadOnlyList<CilInstruction>> rest = [];
        List<PredicateKind> kinds = [];
        foreach (var at in edges)
            if (GuardJump(code[at], at, method, sources, words, draw, out var kind) is { } written)
            {
                rest[at] = written;
                kinds.Add(kind);
            }

        if (rest.Count == 0)
        {
            words.Commit(false);
            edit.Close();
            _hardening.Tally.Resolve(false);

            return;
        }

        List<CilInstruction> rebuilt = [];
        for (var at = 0; at < code.Count; at++)
        {
            rebuilt.Add(code[at]);
            if (rest.TryGetValue(at, out var written)) rebuilt.AddRange(written);
        }

        var replaced = edit.Replace(words.Rebuilt(rebuilt));
        words.Commit(replaced);
        _hardening.Tally.Resolve(replaced);
        if (!replaced || _predicates is null) return;

        foreach (var kind in kinds) _predicates.Count(kind, 1);
    }

    private IReadOnlyList<CilInstruction>? GuardJump(
        CilInstruction jump,
        int at,
        MethodDefinition method,
        ValueSources sources,
        BodyKeyWords words,
        Random draw,
        out PredicateKind kind)
    {
        kind = PredicateKind.Identity;
        if (jump.Operand is not ICilLabel destination) return null;

        var identities = _hardening.Foldable.IdentityPredicates && sources.Has(at);
        var made = PickPredicate(method, words, draw, sources, at, out kind);
        var predicate = made?.Test
                        ?? (identities ? Identity(sources.Pick(at, draw), sources.Pick(at, draw), draw) : null);

        if (predicate is null) return null;

        if (made is null) kind = PredicateKind.Identity;
        var taken = new CilInstruction(CilOpCodes.Brtrue, destination);
        var never = Ending();

        _hardenedJumps.Add(taken);

        jump.OpCode = predicate[0].OpCode;
        jump.Operand = predicate[0].Operand;

        var fails = made?.Fails ?? words.Raising("identity");
        List<CilInstruction> rest = [.. predicate.Skip(1), taken];
        if (fails.Count > 0) rest.AddRange(fails);
        else rest.AddRange(never);

        return rest;
    }

    private KeyPredicate? PickPredicate(
        MethodDefinition method, BodyKeyWords words, Random draw, ValueSources sources, int at, out PredicateKind kind)
    {
        List<PredicateKind> kinds = [];
        if (words.Reads) kinds.Add(PredicateKind.KeyWord);
        if (words.Relates) kinds.Add(PredicateKind.Correlated);
        if (_predicates is not null && _predicates.Invariants.Offers(method))
        {
            kinds.Add(PredicateKind.Invariant);
            if (_hot.Contains(method)) kinds.AddRange([PredicateKind.Invariant, PredicateKind.Invariant]);
        }

        kind = PredicateKind.Identity;
        if (kinds.Count == 0) return null;

        kind = kinds[draw.Next(kinds.Count)];

        switch (kind)
        {
            case PredicateKind.KeyWord:
                return words.LoadTruth(draw, sources, at);
            case PredicateKind.Correlated:
                return words.LoadRelation(draw, sources, at);
            default:
                return _predicates!.Invariants.Test(method, draw) is { } test
                    ? new KeyPredicate(test, words.Raising("invariant"))
                    : null;
        }
    }

    private static List<CilInstruction> Ending()
    {
        return [new CilInstruction(CilOpCodes.Ldnull), new CilInstruction(CilOpCodes.Throw)];
    }

    private List<CilInstruction>? Identity(ValueSource left, ValueSource right, Random draw)
    {
        var width = left.Width is StackWidth.Wide || right.Width is StackWidth.Wide
            ? StackWidth.Wide
            : StackWidth.Narrow;

        var op = Operators[draw.Next(Operators.Length)];
        var x = MbaNode.Of(0);
        var y = MbaNode.Of(1);
        if (OperatorForms.Draw(op, x, y, width, draw, _hardening.Tally) is not { } form)
            return null;

        _hardening.Tally.Offer(FormUse.Predicate, form);

        List<CilInstruction> predicate = [];
        MbaLeaf[] leaves = [left.Leaf(width), right.Leaf(width)];
        form.Write(predicate, leaves, width is StackWidth.Wide);
        OperatorForms.Plain(op, x, y).Write(predicate, leaves, width is StackWidth.Wide);
        predicate.Add(new CilInstruction(CilOpCodes.Ceq));

        return predicate;
    }

    private static List<int> PickSites(List<int> sites, int count, Random draw)
    {
        for (var at = 0; at < count; at++)
        {
            var other = at + draw.Next(sites.Count - at);
            (sites[at], sites[other]) = (sites[other], sites[at]);
        }

        var picked = sites.GetRange(0, count);
        picked.Sort();

        return picked;
    }
}
