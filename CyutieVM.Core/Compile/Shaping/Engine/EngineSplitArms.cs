using System.Buffers.Binary;
using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Compile.Injection;
using CyutieVM.Core.Compile.Injection.Extensions;
using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Emit.Keys;

namespace CyutieVM.Core.Compile.Shaping.Engine;

/// <summary>
///     Writes a run of an emitted engine's body twice. Each copy leaves its values under its own encoding.
/// </summary>
internal sealed class EngineSplitArms : IProtectionStage
{
    private const string Purpose = "engine-split-arms/v1";

    private const int MostRuns = 2;

    private readonly EngineHardening _hardening;
    private readonly KeyWords? _words;
    private readonly IReadOnlySet<CilInstruction> _related;
    private readonly IReadOnlySet<MethodDefinition> _outsideLoops;
    private readonly HashSet<CilInstruction> _marked = new(ReferenceEqualityComparer.Instance);
    private IReadOnlySet<MethodDefinition> _hot = new HashSet<MethodDefinition>();
    private int _runs;

    public EngineSplitArms(EngineHardening hardening, EnginePredicates predicates)
    {
        _hardening = hardening;

        _words = predicates.Words;
        _related = predicates.Related;
        _outsideLoops = predicates.OutsideLoops;
    }

    public string Name => "engine split arms";

    public IReadOnlyList<TypeDefinition> Run(IReadOnlyList<TypeDefinition> injected, RuntimeShaping shaping)
    {
        if (_words is null || _hardening.Dispersal < 1) return injected;

        var draw = new Random(
            BinaryPrimitives.ReadInt32LittleEndian(shaping.Keys.Subkey($"{Purpose}:{_runs++}", 4)));

        var methods = injected.Methods();
        _hot = HotBodies.Find(methods, _outsideLoops);

        foreach (var method in methods) Split(method, draw);

        return injected;
    }

    private void Split(MethodDefinition method, Random draw)
    {
        if (method.CilMethodBody is not { } body || body.ExceptionHandlers.Count > 0) return;
        if (body.Instructions.Count > EngineBodies.Largest) return;
        if (BodyEdit.Open(method) is not { } edit) return;

        var code = body.Instructions;
        var words = new BodyKeyWords(method, EngineEdgeHardener.CanAffordReads(_hot, _related, method, body) ? _words : null, edit);
        var sources = new ValueSources(method, body);
        var eligible = Eligible(method, body);
        if (!sources.Any || eligible.Count == 0 || words.Choose(draw) is not { } keys)
        {
            edit.Close();

            return;
        }

        var runs = new StraightRuns(
                _marked, (c, _, first, last) => Stores(c, first, last, eligible) && !Relates(c, first, last))
            .Find(code, edit, draw);
        var allowed = _hot.Contains(method) ? 1 : Math.Min(_hardening.Dispersal, MostRuns);
        if (runs.Count > allowed) runs = StraightRuns.PickRuns(runs, allowed, draw);

        var split = new BodySplit(method, edit, words, keys, sources, eligible, _marked, draw);
        foreach (var (begin, end) in runs) split.Add(begin, end);

        for (var refused = 0; refused < split.RefusedCount; refused++) _hardening.Tally.RefuseSplit();

        if (split.Runs == 0)
        {
            words.Commit(false);
            edit.Close();

            return;
        }

        var replaced = edit.Replace(words.Rebuilt(split.Rebuilt()));
        words.Commit(replaced);
        if (replaced) _hardening.Tally.Split(split.Runs, split.Values);
    }

    private HashSet<int> Eligible(MethodDefinition method, CilMethodBody body)
    {
        HashSet<int> barred = [];
        foreach (var instruction in body.Instructions)
            if (instruction.OpCode.Code is CilCode.Ldloca or CilCode.Ldloca_S)
                barred.Add(instruction.GetLocalVariableIndex());

        HashSet<int> found = [];
        for (var local = 0; local < body.LocalVariables.Count; local++)
            if (!barred.Contains(local) && WholeLocals.IsWhole(body.LocalVariables[local])
                && !_words!.IsStored(method, body.LocalVariables[local]))
                found.Add(local);

        return found;
    }

    private bool Relates(IList<CilInstruction> code, int begin, int end)
    {
        for (var at = begin; at < end; at++)
            if (_related.Contains(code[at]))
                return true;

        return false;
    }

    private static bool Stores(IList<CilInstruction> code, int begin, int end, HashSet<int> eligible)
    {
        for (var at = begin; at < end; at++)
            if (code[at].IsStloc() && eligible.Contains(code[at].GetLocalVariableIndex()))
                return true;

        return false;
    }
}
