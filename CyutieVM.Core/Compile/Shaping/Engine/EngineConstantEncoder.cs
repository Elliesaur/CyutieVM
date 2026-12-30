using System.Buffers.Binary;
using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Compile.Injection;
using CyutieVM.Core.Compile.Injection.Extensions;
using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Emit.Analysis;
using CyutieVM.Core.Generate.Emit.Keys;

namespace CyutieVM.Core.Compile.Shaping.Engine;

/// <summary>
///     Writes a chosen share of the numbers an emitted engine loads as a key value and what remains of them.
/// </summary>
internal sealed class EngineConstantEncoder : IProtectionStage
{
    private const string Purpose = "engine-constants/v1";

    private const int MostEighths = 2;

    private static readonly MbaOp[] Operators = [MbaOp.Add, MbaOp.Subtract, MbaOp.Xor, MbaOp.And, MbaOp.Or];

    private readonly EngineHardening _hardening;
    private readonly KeyWords? _words;
    private readonly IReadOnlySet<CilInstruction> _related;
    private readonly IReadOnlySet<MethodDefinition> _outsideLoops;
    private readonly IReadOnlySet<CilInstruction> _stated;
    private readonly HashSet<CilInstruction> _encodedInstructions = new(ReferenceEqualityComparer.Instance);
    private IReadOnlySet<MethodDefinition> _hot = new HashSet<MethodDefinition>();
    private int _runs;

    public EngineConstantEncoder(EngineHardening hardening, EnginePredicates predicates)
    {
        _hardening = hardening;

        _words = predicates.Words;
        _related = predicates.Related;
        _outsideLoops = predicates.OutsideLoops;
        _stated = predicates.StatedLoads;
    }

    public string Name => "engine constants";

    public IReadOnlyList<TypeDefinition> Run(IReadOnlyList<TypeDefinition> injected, RuntimeShaping shaping)
    {
        if (!_hardening.Expands || _hardening.ConstantSites < 1 || (_words is null && !_hardening.Foldable.LiteralPairs))
            return injected;

        var draw = new Random(
            BinaryPrimitives.ReadInt32LittleEndian(shaping.Keys.Subkey($"{Purpose}:{_runs++}", 4)));

        var methods = injected.Methods();
        _hot = HotBodies.Find(methods, _outsideLoops);

        foreach (var method in methods) Encode(method, draw);

        return injected;
    }

    private void Encode(MethodDefinition method, Random draw)
    {
        if (method.CilMethodBody is not { } body || body.Instructions.Count > EngineBodies.Largest) return;
        if (BodyEdit.Open(method) is not { } edit) return;

        var code = body.Instructions;
        var sources = new ValueSources(method, body);

        // The key values are read ahead of the whole body and outside every region it declares.
        var words = new BodyKeyWords(method, _words, edit);
        var eighths = 1 + draw.Next(MostEighths);
        var sizes = new AllocationSizes(body);
        List<int> chosen = [];
        List<int> sites = [];
        for (var at = 0; at < code.Count; at++)
        {
            if (Constant(code[at]) is not { Value: < -1 or > 1 }) continue;

            // The arithmetic that masks a stored value is left as written. A number the program stores is not part of
            // it.
            var stated = _stated.Contains(code[at]);
            if (!edit.Reading.Reaches(at) || _encodedInstructions.Contains(code[at])
                || (_related.Contains(code[at]) && !stated)
                || (_words?.Opens(code[at]) ?? false)
                || sizes.Sizes(code[at]))
                continue;

            // Every number the program states is encoded because it says what the program does. The budget only limits
            // the engine's own numbers.
            if (stated) chosen.Add(at);
            else if (draw.Next(8) < eighths) sites.Add(at);
        }

        var room = Math.Max(0, _hardening.ConstantSites - chosen.Count);
        chosen.AddRange(sites.Count > room ? PickSites(sites, room, draw) : sites);
        chosen.Sort();
        Dictionary<int, IReadOnlyList<CilInstruction>> rest = [];
        var keyed = 0;
        foreach (var at in chosen)
        {
            if (Constant(code[at]) is not { } number) continue;

            var reads = !_hot.Contains(method) || _stated.Contains(code[at]);
            if (words.Split(draw, sources, at, reads) is { } picked)
            {
                rest[at] = EncodeWithKey(code[at], number.Wide, number.Value, picked.Local, picked.Value, draw);
                keyed++;
            }
            else if (_hardening.Foldable.LiteralPairs)
            {
                rest[at] = Split(code[at], at, number.Wide, number.Value, sources, draw);
            }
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
        if (replaced) _words?.CountConstants(keyed, rest.Count - keyed);
        _hardening.Tally.Resolve(replaced);
    }

    private List<CilInstruction> EncodeWithKey(
        CilInstruction load, bool wide, long value, CilLocalVariable local, ulong word, Random draw)
    {
        var adds = draw.Next(2) == 0;
        var held = unchecked((long)word);
        var remainder = wide
            ? (adds ? unchecked(value - held) : value ^ held)
            : (adds ? unchecked((int)value - (int)held) : (int)value ^ (int)held);

        load.OpCode = wide ? CilOpCodes.Ldc_I8 : CilOpCodes.Ldc_I4;
        load.Operand = wide ? (object)remainder : unchecked((int)remainder);
        _encodedInstructions.Add(load);

        List<CilInstruction> rest = [new CilInstruction(CilOpCodes.Ldloc, local)];
        if (!wide) rest.Add(new CilInstruction(CilOpCodes.Conv_I4));
        rest.Add(new CilInstruction(adds ? CilOpCodes.Add : CilOpCodes.Xor));

        return rest;
    }

    private List<CilInstruction> Split(
        CilInstruction load, int at, bool wide, long value, ValueSources sources, Random draw)
    {
        var width = wide ? StackWidth.Wide : StackWidth.Narrow;
        var first = draw.NextInt64();
        var second = unchecked(value - first);

        load.OpCode = wide ? CilOpCodes.Ldc_I8 : CilOpCodes.Ldc_I4;
        load.Operand = wide ? (object)first : unchecked((int)first);
        _encodedInstructions.Add(load);

        List<CilInstruction> rest = [];
        if (draw.Next(2) == 0 && sources.Has(at))
        {
            var op = Operators[draw.Next(Operators.Length)];
            var x = MbaNode.Of(0);
            var y = MbaNode.Of(1);
            if (OperatorForms.Draw(op, x, y, width, draw, _hardening.Tally) is { } form)
            {
                var nothing = MbaNode.Binary(MbaOp.Subtract, form, OperatorForms.Plain(op, x, y));
                nothing.Write(
                    rest,
                    [sources.Pick(at, draw).Leaf(width), sources.Pick(at, draw).Leaf(width)],
                    wide);
                rest.Add(new CilInstruction(CilOpCodes.Add));
            }
        }

        var remainder = wide
            ? new CilInstruction(CilOpCodes.Ldc_I8, second)
            : new CilInstruction(CilOpCodes.Ldc_I4, unchecked((int)second));

        _encodedInstructions.Add(remainder);
        rest.Add(remainder);
        rest.Add(new CilInstruction(CilOpCodes.Add));

        return rest;
    }

    private static (bool Wide, long Value)? Constant(CilInstruction instruction)
    {
        if (instruction.IsLdcI4()) return (false, instruction.GetLdcI4Constant());

        return instruction.OpCode.Code is CilCode.Ldc_I8 && instruction.Operand is long value ? (true, value) : null;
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
