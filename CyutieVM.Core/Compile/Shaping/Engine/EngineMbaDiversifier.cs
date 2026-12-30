using System.Buffers.Binary;
using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Compile.Injection;
using CyutieVM.Core.Compile.Injection.Extensions;
using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Emit.Keys;

namespace CyutieVM.Core.Compile.Shaping.Engine;

internal sealed class EngineMbaDiversifier : IProtectionStage
{
    private const string Purpose = "engine-mba/v1";

    private const int MostEighths = 2;

    private const int LinearNodes = 7;

    private readonly EngineHardening _hardening;
    private readonly OperatorRewriter _rewriter;
    private readonly KeyWords? _words;
    private readonly IReadOnlySet<CilInstruction> _related;
    private readonly IReadOnlySet<MethodDefinition> _outsideLoops;
    private IReadOnlySet<MethodDefinition> _hot = new HashSet<MethodDefinition>();
    private int _runs;

    public EngineMbaDiversifier(EngineHardening hardening, OperatorRewriter rewriter, EnginePredicates predicates)
    {
        _hardening = hardening;
        _rewriter = rewriter;

        _words = predicates.Words;
        _related = predicates.Related;
        _outsideLoops = predicates.OutsideLoops;
    }

    public string Name => "engine mba";

    public IReadOnlyList<TypeDefinition> Run(IReadOnlyList<TypeDefinition> injected, RuntimeShaping shaping)
    {
        if (!_hardening.Expands || _hardening.OperatorSites < 1) return injected;

        var draw = new Random(
            BinaryPrimitives.ReadInt32LittleEndian(shaping.Keys.Subkey($"{Purpose}:{_runs++}", 4)));

        var methods = injected.Methods();
        _hot = HotBodies.Find(methods, _outsideLoops);

        foreach (var method in methods) Rewrite(method, draw);

        return injected;
    }

    private void Rewrite(MethodDefinition method, Random draw)
    {
        if (method.CilMethodBody is not { } body || body.Instructions.Count > EngineBodies.Largest) return;
        if (BodyEdit.Open(method) is not { } edit) return;

        var code = body.Instructions;
        var sources = new ValueSources(method, body);
        var words = new BodyKeyWords(method, EngineEdgeHardener.CanAffordReads(_hot, _related, method, body) ? _words : null, edit);
        var keys = words.Reads ? words.Choose(draw) : null;
        if (keys is null && !_hardening.Foldable.LinearRewrites)
        {
            words.Commit(false);
            edit.Close();
            _hardening.Tally.Resolve(false);

            return;
        }

        var sizes = keys is null ? null : new AllocationSizes(body);
        var eighths = 1 + draw.Next(MostEighths);
        List<int> sites = [];
        for (var at = 0; at < code.Count; at++)
            if (!_related.Contains(code[at]) && _rewriter.Operands(code[at], edit.Reading, at) is not null
                && draw.Next(8) < eighths)
                sites.Add(at);

        // The budget counts nodes. Forms larger than linear ones leave fewer sites rewritten and the body grows about
        // as much as with linear forms.
        var budget = Math.Min(sites.Count, _hardening.OperatorSites) * LinearNodes;
        var spent = 0;
        Dictionary<int, IReadOnlyList<CilInstruction>> rest = [];
        foreach (var at in ShuffleSites(sites, draw))
        {
            if (spent >= budget) break;
            if (_rewriter.Operands(code[at], edit.Reading, at) is not { } width) continue;

            var site = at;
            var siteKeys = sizes is not null && sizes.Sizes(code[at]) ? null : keys;
            Func<KeyWord, CilLocalVariable>? bound = null;
            if (siteKeys is not null) bound = word => words.Local(word, sources, site);

            var written = _rewriter.Rewrite(
                code[at],
                width,
                edit.Temp,
                edit.Fresh,
                draw,
                _hardening.Foldable.LinearRewrites,
                _hardening.NonlinearPercent,
                siteKeys,
                bound,
                out var nodes);

            if (written is null) continue;

            rest[at] = written;
            spent += nodes;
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
    }

    private static List<int> ShuffleSites(List<int> sites, Random draw)
    {
        for (var at = 0; at < sites.Count - 1; at++)
        {
            var other = at + draw.Next(sites.Count - at);
            (sites[at], sites[other]) = (sites[other], sites[at]);
        }

        return sites;
    }
}
