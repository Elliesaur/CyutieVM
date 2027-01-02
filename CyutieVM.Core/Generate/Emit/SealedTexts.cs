using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Collections;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Crypto.Primitives;
using CyutieVM.Core.Generate.Emit.Keys;
using CyutieVM.Core.Generate.Forms.Routines;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Providers.Store;

namespace CyutieVM.Core.Generate.Emit;

/// <summary>
///     Seals the texts of a program. The keys are numbers that follow from the readings of the image. A changed program
///     opens them to other texts. The texts and runs that only locked programs use are left to the secret.
/// </summary>
internal sealed class SealedTexts
{
    /// <summary>The most routines that open texts. Each has its own key.</summary>
    private const int MostOpeners = 6;

    // The ten bits above this change a letter. Half of a surrogate pair stays that half and a wrong text is valid.
    private const int LetterShift = 54;

    private const string OpenedAt = "letterOpenedAt";

    private const string Stream = "letterStream";

    private static readonly MeaningType Word = WordMasks.Word;

    private readonly ulong _seed;
    private readonly IReadOnlyList<PooledText> _texts;
    private readonly IReadOnlyList<PooledRun> _runs;

    /// <summary>The texts whose letters a program copies. Nothing may be sealed when it does.</summary>
    private readonly HashSet<int> _copied = [];

    private readonly Dictionary<int, int> _lockedTexts = [];
    private readonly Dictionary<int, int> _lockedRuns = [];
    private readonly List<(int Program, IReadOnlyList<int> Texts)> _users = [];
    private readonly List<ApiMethod> _openers = [];
    private ApiMethod? _opensLetters;
    private ApiMethod? _makes;

    public SealedTexts(
        ulong seed,
        IReadOnlyList<PooledText> texts,
        IReadOnlyList<PooledRun> runs,
        IReadOnlyCollection<MeaningProgram> programs,
        LockedPrograms locks)
    {
        _seed = seed;
        _texts = texts;
        _runs = runs;
        programs = [.. programs.GroupBy(program => program.Id).Select(written => written.Last())];

        var names = programs.ToDictionary(program => program.Id, program => program.Texts().ToHashSet());
        var reads = programs.ToDictionary(program => program.Id, AddressesRead);
        var numbers = programs.ToDictionary(program => program.Id, program => program.Numbers().ToHashSet());

        for (var text = 0; text < texts.Count; text++)
        {
            var (reference, first, end) =
                (texts[text].Reference, texts[text].Run, texts[text].Characters + texts[text].Text.Length);
            var copying = reads.Where(pair => pair.Value.Any(at => at >= first && at < end))
                .Select(pair => pair.Key).ToHashSet();
            if (copying.Count > 0) _copied.Add(text);

            if (FindLock(locks, programs, id => names[id].Contains(reference) || copying.Contains(id)) is { } program)
                _lockedTexts[text] = program;
        }

        for (var run = 0; run < runs.Count; run++)
            if (FindLock(locks, programs, id => numbers[id].Contains(runs[run].Position)) is { } program)
                _lockedRuns[run] = program;

        foreach (var (program, named) in names)
        {
            List<int> used =
            [
                .. Enumerable.Range(0, texts.Count)
                    .Where(text => named.Contains(texts[text].Reference) && !_lockedTexts.ContainsKey(text))
            ];
            if (used.Count > 0) _users.Add((program, used));
        }
    }

    /// <summary>Gets the programs that use strings without a lock and the texts of these strings.</summary>
    public IReadOnlyList<(int Program, IReadOnlyList<int> Texts)> Users => _users;

    /// <summary>Gets the texts that only locked programs use.</summary>
    public IEnumerable<int> LockedTexts => _lockedTexts.Keys;

    private int Openers => Math.Min(_texts.Count, MostOpeners);

    public bool IsLocked(PooledRun run)
    {
        return _lockedRuns.Keys.Any(locked => ReferenceEquals(_runs[locked], run));
    }

    /// <summary>Returns the position and value of every cell that waits on the secret for one locked program.</summary>
    public IReadOnlyList<(long Position, long Value)> LockedCells(int program)
    {
        List<(long Position, long Value)> cells = [];
        foreach (var text in _lockedTexts.Where(pair => pair.Value == program).Select(pair => pair.Key))
        {
            var letters = _copied.Contains(text) ? [.. _texts[text].Text.Select(letter => (long)letter)] : Sealed(text);
            cells.Add((_texts[text].Run, letters.Count));
            cells.AddRange(letters.Select((letter, at) => (_texts[text].Characters + at, letter)));
        }

        foreach (var run in _lockedRuns.Where(pair => pair.Value == program).Select(pair => _runs[pair.Key]))
            cells.AddRange(run.Cells.Select((cell, at) => (run.Position + at, cell)));

        return cells;
    }

    /// <summary>Returns the letters of a text as they are sealed.</summary>
    public IReadOnlyList<long> Sealed(int text)
    {
        var word = unchecked(KeyOf(OpenerOf(text)) + (ulong)_texts[text].Characters);
        var (factor, step) = StreamOf(_seed);
        var stored = new long[_texts[text].Text.Length];
        for (var at = 0; at < stored.Length; at++)
        {
            word = unchecked(word * factor + step);
            stored[at] = _texts[text].Text[at] ^ (long)(word >> LetterShift);
        }

        return stored;
    }

    /// <summary>
    ///     Writes the routines that open a text. One callback writes the making of a string from letters, their count
    ///     and their key and the other one from letters that are open.
    /// </summary>
    public void WriteRoutines(
        IEngineTarget target,
        IReadOnlyList<ApiMethod> access,
        Func<MeaningValue, MeaningValue, MeaningValue, MeaningValue> opens,
        Func<MeaningValue, MeaningValue, MeaningValue> makes)
    {
        for (var opener = 0; opener < Openers; opener++)
        {
            var key = unchecked((long)KeyOf(opener));
            _openers.Add(WriteMaking(target, $"textOpened{opener}", access, (letters, count) =>
                opens(letters, count, WordMasks.Sum(target, target.StatedConstant(Word, key, true), letters))));
        }

        if (_copied.Count == 0) return;

        _makes = WriteMaking(target, "textMade", access, makes);
        _opensLetters = WriteLetters(target, access);
    }

    /// <summary>Writes the making of a text's string into a position. Nothing happens if it is made.</summary>
    public void WriteOpening(IEngineTarget target, int text, long held)
    {
        target.Call(
            _copied.Contains(text)
                ? _makes ?? throw new EmissionException("No routine makes the string of letters that are open.")
                : _openers[OpenerOf(text)],
            [
                target.Constant(Word, _texts[text].Characters),
                target.Constant(Word, _texts[text].Text.Length),
                target.Constant(Word, held)
            ]);
    }

    /// <summary>Writes the opening of all letters that programs without a lock copy. It may run once.</summary>
    public void WriteLettersOpening(IEngineTarget target)
    {
        foreach (var text in _copied.Order())
            if (!_lockedTexts.ContainsKey(text) && _texts[text].Text.Length > 0)
                target.Call(
                    _opensLetters!,
                    [
                        target.Constant(Word, _texts[text].Characters),
                        target.Constant(Word, _texts[text].Characters + _texts[text].Text.Length)
                    ]);
    }

    /// <summary>Opens the letter on the stack and moves its key on to the next one.</summary>
    public static void WriteNext(CilMethodBody body, Parameter key, ulong seed)
    {
        var (factor, step) = StreamOf(seed);
        var il = body.Instructions;
        il.Add(CilOpCodes.Ldarg, key);
        il.Add(CilOpCodes.Ldc_I8, unchecked((long)factor));
        il.Add(CilOpCodes.Mul);
        il.Add(CilOpCodes.Ldc_I8, unchecked((long)step));
        il.Add(CilOpCodes.Add);
        il.Add(CilOpCodes.Starg, key);
        il.Add(CilOpCodes.Ldarg, key);
        il.Add(CilOpCodes.Ldc_I4, LetterShift);
        il.Add(CilOpCodes.Shr_Un);
        il.Add(CilOpCodes.Xor);
    }

    // The letters that are opened in place have a key of their own.
    private int OpenerOf(int text)
    {
        return _copied.Contains(text) ? MostOpeners : text % Openers;
    }

    private static ApiMethod WriteMaking(
        IEngineTarget target,
        string name,
        IReadOnlyList<ApiMethod> access,
        Func<MeaningValue, MeaningValue, MeaningValue> makes)
    {
        var making = target.DeclareRoutine(name, null, [Word, Word, Word]);
        var (letters, count, held) = target.Begin(making);
        var constants = target.Constant(Word, StoredClasses.Ordinal(LifetimeClass.Constant));
        var past = target.Label();
        var before = StoreSite.Read(target, access[StoreRoutines.Read], constants, held);
        target.GoToWhen(WordMasks.AnyBitSet(target, before), true, past);
        StoreSite.Write(target, access[StoreRoutines.Write], constants, held, makes(letters, count));
        target.Mark(past);
        target.Return(null);
        target.End();

        return making;
    }

    private ApiMethod WriteLetters(IEngineTarget target, IReadOnlyList<ApiMethod> access)
    {
        var (factor, step) = StreamOf(_seed);
        var at = target.DeclareState(OpenedAt, Word);
        var stream = target.DeclareState(Stream, Word);
        var opens = target.DeclareRoutine("lettersOpened", null, [Word, Word]);
        var (first, end) = target.Begin(opens);
        var key = target.StatedConstant(Word, unchecked((long)KeyOf(MostOpeners)), true);
        target.Write(stream, WordMasks.Sum(target, key, first));
        target.Write(at, first);

        var next = target.Label();
        target.Mark(next);
        var word = WordMasks.Sum(
            target,
            target.Compute(
                MeaningEffect.Multiply,
                Word,
                [target.Read(stream), target.Constant(Word, unchecked((long)factor))]),
            target.Constant(Word, unchecked((long)step)));
        target.Write(stream, word);

        var cells = target.Constant(Word, StoredClasses.Ordinal(LifetimeClass.Dynamic));
        var place = target.Read(at);
        var letter = target.Compute(
            MeaningEffect.Xor,
            Word,
            [
                StoreSite.Read(target, access[StoreRoutines.Read], cells, place),
                target.Compute(MeaningEffect.ShiftRight, Word, [word, target.Constant(Word, LetterShift)])
            ]);
        StoreSite.Write(target, access[StoreRoutines.Write], cells, place, letter);
        target.Write(at, WordMasks.Sum(target, place, target.Constant(Word, 1)));
        target.GoToWhen(target.Compare(MeaningRelation.Less, target.Read(at), end), true, next);
        target.Return(null);
        target.End();

        return opens;
    }

    // Only the copying of a literal reads a cell at an address that the build knows. The address is a constant or the
    // sum of two.
    private static HashSet<long> AddressesRead(MeaningProgram program)
    {
        HashSet<long> addresses = [];
        foreach (var operation in program.Operations)
            switch (operation)
            {
                case { Effect: MeaningEffect.Read, Operands: [var address, ..] } when MeaningProgram.IsNumber(address):
                    addresses.Add(address.Bits);
                    break;
                case { Effect: MeaningEffect.Add, Operands: [var start, var distance] }
                    when MeaningProgram.IsNumber(start) && MeaningProgram.IsNumber(distance):
                    addresses.Add(unchecked(start.Bits + distance.Bits));
                    break;
            }

        return addresses;
    }

    // What a program without a lock uses as well is no secret.
    private static int? FindLock(
        LockedPrograms locks, IReadOnlyCollection<MeaningProgram> programs, Func<int, bool> uses)
    {
        if (locks.Programs.Count == 0) return null;

        List<int> users = [.. programs.Select(program => program.Id).Where(uses)];

        return users.Count > 0 && users.TrueForAll(program => locks.PartOf(program) is not null) ? users[0] : null;
    }

    private ulong KeyOf(int opener)
    {
        return SeededRandom.Hash(_seed, $"sealed-text/{opener}");
    }

    private static (ulong Factor, ulong Step) StreamOf(ulong seed)
    {
        return (
            SeededRandom.Hash(seed, "sealed-text/factor") & ~7UL | 5UL,
            SeededRandom.Hash(seed, "sealed-text/step") | 1UL);
    }
}
