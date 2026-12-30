using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Emit.Analysis;
using CyutieVM.Core.Generate.Emit.Keys;

namespace CyutieVM.Core.Compile.Shaping.Engine;

/// <summary>The key values one body may read. The first instructions of the body read each one into a local.</summary>
internal sealed class BodyKeyWords
{
    public const int MostFresh = 2;

    private readonly MethodDefinition _method;
    private readonly BodyEdit _edit;
    private readonly KeyWords? _words;
    private readonly Dictionary<int, CilLocalVariable> _pending = [];
    private readonly Dictionary<int, (CilLocalVariable Multiplier, CilLocalVariable Inverse, CilLocalVariable Steps)> _declaredLocals = [];
    private KeyedWords? _keyedWords;

    public BodyKeyWords(MethodDefinition method, KeyWords? words, BodyEdit edit)
    {
        _method = method;
        _edit = edit;
        _words = words is not null && words.Allows(method) ? words : null;
    }

    public bool Reads => _words is not null;

    public bool Relates => _words is { Moves: true };

    public (CilLocalVariable Local, ulong Value)? Split(Random draw, ValueSources sources, int at, bool adds)
    {
        if (_words is null) return null;

        if (adds && _pending.Count < MostFresh)
        {
            var fresh = _words.Draw(draw);

            return (Word(fresh.Ordinal, sources, [at]), fresh.Value);
        }

        List<KeyWord> reusable = [];
        for (var ordinal = 0; ordinal < KeyWords.Offered; ordinal++)
        {
            var word = _words.Draw(ordinal);
            if (_pending.ContainsKey(ordinal) || WritesLocal(ordinal, sources, [at])) reusable.Add(word);
        }

        if (reusable.Count == 0) return null;

        var picked = reusable[draw.Next(reusable.Count)];

        return (Word(picked.Ordinal, sources, [at]), picked.Value);
    }

    /// <summary>
    ///     Writes a test that leaves one on the stack exactly when the seed is the one the build was made for.
    /// </summary>
    public KeyPredicate? LoadTruth(Random draw, ValueSources sources, int at)
    {
        if (_words is null) return null;

        var (first, second) = Pair(draw);
        var one = Word(first.Ordinal, sources, [at]);
        var two = Word(second.Ordinal, sources, [at]);

        List<CilInstruction> test =
        [
            new CilInstruction(CilOpCodes.Ldloc, one),
            new CilInstruction(CilOpCodes.Ldloc, two),
            new CilInstruction(CilOpCodes.Xor),
            new CilInstruction(CilOpCodes.Ldc_I8, unchecked((long)(first.Value ^ second.Value))),
            new CilInstruction(CilOpCodes.Ceq)
        ];

        List<CilInstruction> fails = [];
        if (EngineInstruments.RaisesFalseEdge) fails = RaisingKeyWords(first, second, one, two);

        return new KeyPredicate(test, fails);
    }

    public KeyedWords? Choose(Random draw)
    {
        if (_words is null) return null;
        if (_keyedWords is not null) return _keyedWords;

        List<int> ordinals = [.. _words.LoadedOrdinals(_method).OrderBy(_ => draw.Next())];
        if (ordinals.Count > 2) ordinals.RemoveRange(2, ordinals.Count - 2);

        while (ordinals.Count < 2)
        {
            var word = _words.Draw(draw);
            if (!ordinals.Contains(word.Ordinal)) ordinals.Add(word.Ordinal);
        }

        _keyedWords = new KeyedWords(
            new KeyWord(ordinals[0], _words.Meant(ordinals[0])), new KeyWord(ordinals[1], _words.Meant(ordinals[1])));

        return _keyedWords;
    }

    public CilLocalVariable Local(KeyWord word, ValueSources sources, int at)
    {
        return Word(word.Ordinal, sources, [at]);
    }

    public EncodingKeys Keys(KeyWord first, KeyWord second, ValueSources sources, IReadOnlyList<int> at)
    {
        var (multiplier, inverse) = DeclareLocals(first.Ordinal, sources, at);

        return new EncodingKeys(Word(first.Ordinal, sources, at), Word(second.Ordinal, sources, at), multiplier, inverse);
    }

    /// <summary>
    ///     Writes a test that leaves one on the stack exactly when two key values the engine keeps related are related.
    /// </summary>
    public KeyPredicate? LoadRelation(Random draw, ValueSources sources, int at)
    {
        if (_words is not { Moves: true }) return null;

        var pair = _words.Pair(draw);
        var one = Word(pair.First, sources, [at]);
        var two = Word(pair.Second, sources, [at]);

        List<CilInstruction> test = [new CilInstruction(CilOpCodes.Ldloc, one)];
        pair.Relation.Write(test);
        test.Add(new CilInstruction(CilOpCodes.Ldloc, two));
        test.Add(new CilInstruction(CilOpCodes.Ceq));

        return new KeyPredicate(test, Raising("correlated"));
    }

    public List<CilInstruction> Raising(string kind)
    {
        if (!EngineInstruments.RaisesFalseEdge) return [];

        return BuildThrow($"false {kind} predicate in {_method.Name}", [], 0);
    }

    public List<CilInstruction> Rebuilt(List<CilInstruction> instructions)
    {
        if (_words is null || (_pending.Count == 0 && _declaredLocals.Count == 0)) return [.. instructions];

        List<CilInstruction> opened = [];
        foreach (var (ordinal, (multiplier, inverse, steps)) in _declaredLocals.ToList())
        {
            if (!Loads(instructions, multiplier) && !Loads(instructions, inverse))
            {
                _declaredLocals.Remove(ordinal);

                continue;
            }

            opened.AddRange(EncodingKeys.Opening(Opening(ordinal), multiplier, inverse, steps));
        }

        List<CilInstruction> entry = [];
        foreach (var (ordinal, local) in _pending.ToList())
        {
            if (Loads(instructions, local) || Loads(opened, local))
                entry.AddRange(_words.Read(_method, ordinal, local));
            else
                _pending.Remove(ordinal);
        }

        _words.AddToOpening(opened);

        return [.. entry, .. opened, .. instructions];
    }

    public void Commit(bool replaced)
    {
        if (replaced && _words is not null)
        {
            if (_pending.Count > 0) _words.RecordLocals(_method, _pending);
            if (_declaredLocals.Count > 0) _words.RecordMultipliers(_method, _declaredLocals);
        }

        _pending.Clear();
        _declaredLocals.Clear();
    }

    private List<CilInstruction> RaisingKeyWords(KeyWord first, KeyWord second, CilLocalVariable one, CilLocalVariable two)
    {
        var words = _words ?? throw new InvalidOperationException("This body uses no key values.");
        var module = _method.DeclaringModule ?? throw new InvalidOperationException("This body belongs to no module.");
        var boxed = module.CorLibTypeFactory.Int64.ToTypeDefOrRef();

        List<CilInstruction> arguments = [];
        StoreArgument(arguments, 0, [new CilInstruction(CilOpCodes.Ldloc, one)], boxed);
        StoreArgument(arguments, 1, [new CilInstruction(CilOpCodes.Ldloc, two)], boxed);
        StoreArgument(arguments, 2, words.Load(_method, first.Ordinal), boxed);
        StoreArgument(arguments, 3, words.Load(_method, second.Ordinal), boxed);

        return BuildThrow(
            $"false key word predicate in {_method.Name} over values {first.Ordinal} and {second.Ordinal}, "
            + $"expected {first.Value:X16} and {second.Value:X16}, read {{0:X16}} and {{1:X16}}, "
            + "read again {2:X16} and {3:X16}",
            arguments,
            4);
    }

    private static void StoreArgument(
        List<CilInstruction> arguments, int at, List<CilInstruction> value, ITypeDefOrRef boxed)
    {
        arguments.Add(new CilInstruction(CilOpCodes.Dup));
        arguments.Add(new CilInstruction(CilOpCodes.Ldc_I4, at));
        arguments.AddRange(value);
        arguments.Add(new CilInstruction(CilOpCodes.Box, boxed));
        arguments.Add(new CilInstruction(CilOpCodes.Stelem_Ref));
    }

    private List<CilInstruction> BuildThrow(string message, List<CilInstruction> arguments, int count)
    {
        var module = _method.DeclaringModule ?? throw new InvalidOperationException("This body belongs to no module.");
        var importer = module.DefaultImporter;
        List<CilInstruction> raise = [new CilInstruction(CilOpCodes.Ldstr, message)];

        if (count > 0)
        {
            raise.Add(new CilInstruction(CilOpCodes.Ldc_I4, count));
            raise.Add(new CilInstruction(CilOpCodes.Newarr, module.CorLibTypeFactory.Object.ToTypeDefOrRef()));
            raise.AddRange(arguments);
            raise.Add(new CilInstruction(
                CilOpCodes.Call,
                importer.ImportMethod(typeof(string).GetMethod(nameof(string.Format), [typeof(string), typeof(object[])])!)));
        }

        raise.Add(new CilInstruction(
            CilOpCodes.Newobj,
            importer.ImportMethod(typeof(InvalidProgramException).GetConstructor([typeof(string)])!)));
        raise.Add(new CilInstruction(CilOpCodes.Throw));

        return raise;
    }

    private (KeyWord First, KeyWord Second) Pair(Random draw)
    {
        var words = _words ?? throw new InvalidOperationException("This body uses no key values.");
        var first = words.Draw(draw);
        KeyWord second;
        do
        {
            second = words.Draw(draw);
        } while (second.Ordinal == first.Ordinal);

        return (first, second);
    }

    private CilLocalVariable Word(int ordinal, ValueSources sources, IReadOnlyList<int> at)
    {
        if (_pending.TryGetValue(ordinal, out var pending)) return pending;
        if (_words is null) throw new InvalidOperationException("This body uses no key values.");
        if (WritesLocal(ordinal, sources, at)) return _words.LocalFor(_method, ordinal)!;

        var fresh = _edit.Fresh(StackWidth.Wide);
        _pending[ordinal] = fresh;

        return fresh;
    }

    private (CilLocalVariable Multiplier, CilLocalVariable Inverse) DeclareLocals(int ordinal, ValueSources sources, IReadOnlyList<int> at)
    {
        if (_declaredLocals.TryGetValue(ordinal, out var pending)) return (pending.Multiplier, pending.Inverse);

        var words = _words ?? throw new InvalidOperationException("This body uses no key values.");
        if (words.MultiplierLocalsOf(_method, ordinal) is { } held && Writes(sources, at, held.Multiplier) && Writes(sources, at, held.Inverse))
            return held;

        var fresh = (_edit.Fresh(StackWidth.Wide), _edit.Fresh(StackWidth.Wide), _edit.Fresh(StackWidth.Wide));
        _declaredLocals[ordinal] = fresh;

        return (fresh.Item1, fresh.Item2);
    }

    private CilLocalVariable Opening(int ordinal)
    {
        if (_pending.TryGetValue(ordinal, out var pending)) return pending;

        var fresh = _edit.Fresh(StackWidth.Wide);
        _pending[ordinal] = fresh;

        return fresh;
    }

    private bool WritesLocal(int ordinal, ValueSources sources, IReadOnlyList<int> at)
    {
        return _words!.LocalFor(_method, ordinal) is { } held && Writes(sources, at, held);
    }

    private static bool Writes(ValueSources sources, IReadOnlyList<int> at, CilLocalVariable local)
    {
        foreach (var position in at)
            if (!sources.Writes(position, local))
                return false;

        return true;
    }

    private static bool Loads(List<CilInstruction> instructions, CilLocalVariable local)
    {
        foreach (var instruction in instructions)
            if (instruction.IsLdloc() && ReferenceEquals(instruction.Operand, local))
                return true;

        return false;
    }
}
