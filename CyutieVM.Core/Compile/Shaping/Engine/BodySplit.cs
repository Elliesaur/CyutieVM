using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Generate.Emit.Analysis;

namespace CyutieVM.Core.Compile.Shaping.Engine;

/// <summary>Writes runs of one body as two arms that use different key value encodings until they join.</summary>
internal sealed class BodySplit
{
    private const int MostLocals = 3;

    private readonly MethodDefinition _method;
    private readonly BodyEdit _edit;
    private readonly BodyKeyWords _words;
    private readonly KeyedWords _keys;
    private readonly ValueSources _sources;
    private readonly IReadOnlySet<int> _eligible;
    private readonly HashSet<CilInstruction> _markedInstructions;
    private readonly Random _draw;
    private readonly Dictionary<int, List<CilInstruction>> _before = [];
    private readonly Dictionary<int, List<CilInstruction>> _after = [];

    public BodySplit(
        MethodDefinition method,
        BodyEdit edit,
        BodyKeyWords words,
        KeyedWords keys,
        ValueSources sources,
        IReadOnlySet<int> eligible,
        HashSet<CilInstruction> marked,
        Random draw)
    {
        _method = method;
        _edit = edit;
        _words = words;
        _keys = keys;
        _sources = sources;
        _eligible = eligible;
        _markedInstructions = marked;
        _draw = draw;
    }

    public int Runs { get; private set; }

    public int Values { get; private set; }

    public int RefusedCount { get; private set; }

    public bool Add(int begin, int end)
    {
        var code = _edit.Body.Instructions;
        if (!_sources.Has(begin)) return false;

        var chosen = StoredLocals(code, begin, end);
        if (chosen.Count == 0) return false;

        var encodings = ProveLocals(chosen);
        if (encodings is null)
        {
            RefusedCount++;

            return false;
        }

        var bit = _edit.Fresh(StackWidth.Narrow);
        var keysA = _words.Keys(_keys.First, _keys.Second, _sources, [begin]);
        var keysB = _words.Keys(_keys.Second, _keys.First, _sources, [begin]);

        var armB = Copy(code, begin, end, chosen, encodings, keysB);
        var head = Head(begin, bit, armB[0]);
        Inside(code, begin, end, chosen, encodings, keysA);
        Append(_before, begin, head, true);
        Append(_before, end, Tail(armB, bit, chosen, encodings, keysA, keysB), false);

        Runs++;
        Values += chosen.Count;

        return true;
    }

    public List<CilInstruction> Rebuilt()
    {
        var code = _edit.Body.Instructions;
        List<CilInstruction> rebuilt = [];
        for (var at = 0; at < code.Count; at++)
        {
            if (_before.TryGetValue(at, out var ahead)) rebuilt.AddRange(ahead);

            rebuilt.Add(code[at]);
            if (_after.TryGetValue(at, out var behind)) rebuilt.AddRange(behind);
        }

        return rebuilt;
    }

    private static void Append(
        Dictionary<int, List<CilInstruction>> where, int at, List<CilInstruction> added, bool first)
    {
        if (!where.TryGetValue(at, out var held))
        {
            where[at] = added;

            return;
        }

        if (first) held.InsertRange(0, added);
        else held.AddRange(added);
    }

    private static int? LocalIndex(CilInstruction instruction)
    {
        return instruction.IsLdloc() || instruction.IsStloc() ? instruction.GetLocalVariableIndex() : null;
    }

    private static ICilLabel Label(CilInstruction instruction)
    {
        return new CilInstructionLabel(instruction);
    }

    private List<int> StoredLocals(IList<CilInstruction> code, int begin, int end)
    {
        List<int> chosen = [];
        for (var at = begin; at < end && chosen.Count < MostLocals; at++)
            if (code[at].IsStloc() && LocalIndex(code[at]) is { } local
                && _eligible.Contains(local) && !chosen.Contains(local))
                chosen.Add(local);

        return chosen;
    }

    private Dictionary<int, (ValueEncoding A, ValueEncoding B)>? ProveLocals(List<int> chosen)
    {
        var module = _method.DeclaringModule ?? throw new InvalidOperationException("This body belongs to no module.");
        var first = _keys.First.Value;
        var second = _keys.Second.Value;
        var provingA = EncodingKeys.Standalone(module);
        var provingB = EncodingKeys.Standalone(module);
        Dictionary<int, (ValueEncoding A, ValueEncoding B)> encodings = [];
        foreach (var local in chosen)
        {
            var wide = WholeLocals.IsWide(_edit.Body.LocalVariables[local]);
            var mask = wide ? ulong.MaxValue : 0xFFFF_FFFFUL;
            var a = ValueEncoding.Draw(wide, _draw);
            var b = ValueEncoding.Draw(wide, _draw);
            if (((first | 1) & mask) == ((second | 1) & mask)
                || !a.Proves(provingA, first, second, _draw)
                || !b.Proves(provingB, second, first, _draw))
                return null;

            encodings[local] = (a, b);
        }

        return encodings;
    }

    private List<CilInstruction> Head(int at, CilLocalVariable bit, CilInstruction target)
    {
        List<CilInstruction> head = [];
        _sources.Pick(at, _draw).Leaf(StackWidth.Narrow).Load(head);
        head.Add(new CilInstruction(CilOpCodes.Ldc_I4, 1 << _draw.Next(31)));
        head.Add(new CilInstruction(CilOpCodes.And));
        head.Add(new CilInstruction(CilOpCodes.Stloc, bit));
        head.Add(new CilInstruction(CilOpCodes.Ldloc, bit));
        head.Add(new CilInstruction(CilOpCodes.Brtrue, Label(target)));

        return head;
    }

    private void Inside(
        IList<CilInstruction> code,
        int begin,
        int end,
        List<int> chosen,
        Dictionary<int, (ValueEncoding A, ValueEncoding B)> encodings,
        EncodingKeys keys)
    {
        HashSet<int> written = [];
        for (var at = begin; at < end; at++)
        {
            _markedInstructions.Add(code[at]);
            if (LocalIndex(code[at]) is not { } local || !chosen.Contains(local)) continue;

            if (code[at].IsStloc())
            {
                Append(_before, at, encodings[local].A.Encode(keys), false);
                written.Add(local);
            }
            else if (written.Contains(local))
            {
                Append(_after, at, encodings[local].A.Decode(keys), false);
            }
        }
    }

    private List<CilInstruction> Copy(
        IList<CilInstruction> code,
        int begin,
        int end,
        List<int> chosen,
        Dictionary<int, (ValueEncoding A, ValueEncoding B)> encodings,
        EncodingKeys keys)
    {
        List<CilInstruction> arm = [];
        HashSet<int> written = [];
        for (var at = begin; at < end; at++)
        {
            var clone = new CilInstruction(code[at].OpCode, code[at].Operand);
            _markedInstructions.Add(clone);
            if (LocalIndex(code[at]) is not { } local || !chosen.Contains(local))
            {
                arm.Add(clone);

                continue;
            }

            if (code[at].IsStloc())
            {
                arm.AddRange(encodings[local].B.Encode(keys));
                arm.Add(clone);
                written.Add(local);
            }
            else
            {
                arm.Add(clone);
                if (written.Contains(local)) arm.AddRange(encodings[local].B.Decode(keys));
            }
        }

        return arm;
    }

    private List<CilInstruction> Tail(
        List<CilInstruction> armB,
        CilLocalVariable bit,
        List<int> chosen,
        Dictionary<int, (ValueEncoding A, ValueEncoding B)> encodings,
        EncodingKeys keysA,
        EncodingKeys keysB)
    {
        var landing = new CilInstruction(CilOpCodes.Nop);
        var done = new CilInstruction(CilOpCodes.Nop);
        List<CilInstruction> decodeA = [];
        List<CilInstruction> decodeB = [];
        foreach (var local in chosen)
        {
            var variable = _edit.Body.LocalVariables[local];
            decodeA.Add(new CilInstruction(CilOpCodes.Ldloc, variable));
            decodeA.AddRange(encodings[local].A.Decode(keysA));
            decodeA.Add(new CilInstruction(CilOpCodes.Stloc, variable));
            decodeB.Add(new CilInstruction(CilOpCodes.Ldloc, variable));
            decodeB.AddRange(encodings[local].B.Decode(keysB));
            decodeB.Add(new CilInstruction(CilOpCodes.Stloc, variable));
        }

        List<CilInstruction> tail = [new CilInstruction(CilOpCodes.Br, Label(landing)), .. armB, landing];
        tail.Add(new CilInstruction(CilOpCodes.Ldloc, bit));
        tail.Add(new CilInstruction(CilOpCodes.Brtrue, Label(decodeB[0])));
        tail.AddRange(decodeA);
        tail.Add(new CilInstruction(CilOpCodes.Br, Label(done)));
        tail.AddRange(decodeB);
        tail.Add(done);

        return tail;
    }
}
