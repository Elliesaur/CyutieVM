using System.Buffers.Binary;
using AsmResolver.DotNet;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Compile.Injection.Extensions;
using CyutieVM.Core.Generate.Emit.Analysis;

namespace CyutieVM.Core.Compile.Shaping.Engine;

/// <summary>Writes a run of an emitted engine's body twice. A value of the run selects which copy is entered.</summary>
internal sealed class EngineDispersal : IProtectionStage
{
    private const string Purpose = "engine-dispersal/v1";

    private const int MostRuns = 2;

    private readonly EngineHardening _hardening;
    private readonly OperatorRewriter _rewriter;
    private readonly HashSet<CilInstruction> _marked = new(ReferenceEqualityComparer.Instance);
    private int _runs;

    public EngineDispersal(EngineHardening hardening, OperatorRewriter rewriter)
    {
        _hardening = hardening;
        _rewriter = rewriter;
    }

    public string Name => "engine dispersal";

    public IReadOnlyList<TypeDefinition> Run(IReadOnlyList<TypeDefinition> injected, RuntimeShaping shaping)
    {
        if (_hardening.Dispersal < 1) return injected;

        var draw = new Random(
            BinaryPrimitives.ReadInt32LittleEndian(shaping.Keys.Subkey($"{Purpose}:{_runs++}", 4)));

        foreach (var method in injected.Methods()) Disperse(method, draw);

        return injected;
    }

    private void Disperse(MethodDefinition method, Random draw)
    {
        if (method.CilMethodBody is not { } body || body.ExceptionHandlers.Count > 0) return;
        if (body.Instructions.Count > EngineBodies.Largest) return;
        if (BodyEdit.Open(method) is not { } edit) return;

        var code = body.Instructions;
        var sources = new ValueSources(method, body);
        List<(int From, int To)> runs = sources.Any ? new StraightRuns(_marked, HasRewrite).Find(code, edit, draw) : [];
        var allowed = Math.Min(_hardening.Dispersal, MostRuns);
        if (runs.Count > allowed) runs = StraightRuns.PickRuns(runs, allowed, draw);

        Dictionary<int, IReadOnlyList<CilInstruction>> before = [];
        foreach (var (begin, end) in runs)
        {
            if (!sources.Has(begin)) continue;

            before[begin] = Selector(sources.Pick(begin, draw), out var copy, code, begin, end, edit, draw);
            before[end] = copy;
        }

        if (before.Count == 0)
        {
            edit.Close();
            _hardening.Tally.Resolve(false);

            return;
        }

        List<CilInstruction> rebuilt = [];
        for (var at = 0; at < code.Count; at++)
        {
            if (before.TryGetValue(at, out var inserted)) rebuilt.AddRange(inserted);
            rebuilt.Add(code[at]);
        }

        _hardening.Tally.Resolve(edit.Replace(rebuilt));
    }

    private List<CilInstruction> Selector(
        ValueSource source,
        out List<CilInstruction> after,
        IList<CilInstruction> code,
        int begin,
        int end,
        BodyEdit edit,
        Random draw)
    {
        List<CilInstruction> copy = [];
        for (var at = begin; at < end; at++)
        {
            var clone = new CilInstruction(code[at].OpCode, code[at].Operand);
            copy.Add(clone);
            _marked.Add(code[at]);
            _marked.Add(clone);

            if (_rewriter.Operands(code[at], edit.Reading, at) is { } width
                && _rewriter.Rewrite(clone, width, edit.Temp, edit.Fresh, draw, true, 0, null, null, out _) is { } rest)
                copy.AddRange(rest);
        }

        var landing = new CilInstruction(CilOpCodes.Nop);
        after = [new CilInstruction(CilOpCodes.Br, new CilInstructionLabel(landing)), .. copy, landing];

        List<CilInstruction> selector = [];
        source.Leaf(StackWidth.Narrow).Load(selector);
        selector.Add(new CilInstruction(CilOpCodes.Ldc_I4, 1 << draw.Next(31)));
        selector.Add(new CilInstruction(CilOpCodes.And));
        selector.Add(new CilInstruction(CilOpCodes.Brtrue, new CilInstructionLabel(copy[0])));

        return selector;
    }

    private bool HasRewrite(IList<CilInstruction> code, StackReading reading, int begin, int end)
    {
        for (var at = begin; at < end; at++)
            if (_rewriter.Operands(code[at], reading, at) is not null)
                return true;

        return false;
    }
}
