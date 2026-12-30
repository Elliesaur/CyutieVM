using CyutieVM.Core.Crypto.Primitives;
using CyutieVM.Core.Generate.Emit.Keys;
using CyutieVM.Core.Generate.Executed;
using CyutieVM.Core.Generate.Forms.Routines;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Providers.Boundary;
using CyutieVM.Core.Generate.Providers.Program;
using CyutieVM.Core.Generate.Providers.Store;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Emit;

// The half of `ProgramDriver` that stores a program as records in the constant class and runs them.
internal sealed partial class ProgramDriver
{
    private const string ExecutesRoutine = "programExecutes";
    private const string ExecutesOneRoutine = "programExecuted";
    private const string HandlesRoutine = "kindHandled";
    private const string RecordsRoutine = "recordsLaid";

    private const ulong Executing = 0x45_58_45_43_55_54_45_44UL;

    private const int TableField = 1 << 16;

    private const int RotationField = TableField + 1;

    private const int Spreading = 1 << 20;

    private const int Turning = 1 << 24;

    private const ulong Learning = 0x4C_45_41_52_4E_45_44_00UL;

    private readonly IReadOnlySet<int> _executes;
    private readonly ExecutedKnobs _execution;
    private readonly Dictionary<string, ExecutedKind> _kinds = new(StringComparer.Ordinal);
    private readonly List<ExecutedKind> _newKinds = [];
    private readonly List<ExecutedTable> _tables = [];
    private readonly List<ExecutedTable> _tablesPending = [];
    private LearnedPatterns _patterns = LearnedPatterns.None;
    private int _planned;
    private WordStream? _executeWords;
    private ulong _maskSeed;
    private long _rotationStep;
    private bool _rotating;
    private int _handlersDeclared;
    private int _numbered;
    private ApiMethod? _executor;

    private (MeaningValue Record, MeaningValue Key, MeaningOp Template, int Offset, IReadOnlyList<MeaningValue> Fields)?
        _executing;

    private void Executes()
    {
        if (_executes.Count == 0) return;

        _executeWords = new WordStream(_build.Variant.Seed, Executing);
        _maskSeed = _executeWords.Next();
        _rotationStep = unchecked((long)(_executeWords.Next() | 1UL));
        _rotating = _execution.Rotates && !_build.Target.Isolates;
        _executor = _build.Target.DeclareRoutine(
            ExecutesRoutine, WordMasks.Word, [WordMasks.Word, WordMasks.Word, WordMasks.Word]);
        LearnPatterns();
    }

    private void LearnPatterns()
    {
        if (_execution.Patterns == 0) return;

        List<PatternSequence> sequences = [];
        HashSet<string> singles = new(StringComparer.Ordinal);
        foreach (var program in _programs.Values.OrderBy(program => program.Id))
        {
            if (!_executes.Contains(program.Id)) continue;

            var sequence = FindSequence(program);
            sequences.Add(sequence);
            singles.UnionWith(sequence.Keys);
        }

        var most = _execution.Patterns;
        if (_execution.Widest is { } widest)
            most = Math.Min(most, Math.Max(0, widest / _execution.Bodies - singles.Count));

        var tie = new WordStream(_build.Variant.Seed, Executing ^ Learning).Next();
        _patterns = LearnedPatterns.Learn(sequences, most, _execution.LongestPattern, tie);
        _planned = singles.Count + _patterns.Lengths.Count;
        _tally.Learned(_patterns.Lengths, _patterns.Covered);
    }

    private PatternSequence FindSequence(MeaningProgram program)
    {
        var blocks = program.Blocks().ToHashSet();
        var entered = ExecutedRecords.Entered(program);
        var count = program.Operations.Count;
        var depth = Depths(program);

        var keys = new string[count];
        var joins = new bool[count];
        var weights = new int[count];
        for (var at = 0; at < count; at++)
        {
            keys[at] = KindKeyOf(program, at);
            joins[at] = Joins(program, at, blocks, entered);
            weights[at] = 1 << (3 * Math.Min(depth[at], 3));
        }

        return new PatternSequence(keys, joins, weights, (start, run) => Passing(program, start, run));
    }

    private static int Passing(MeaningProgram program, int at, int count)
    {
        if (count < 2) return 0;

        var flow = Flowed(program, at, count, true);

        return (2 * flow.Forwards.Count) + flow.Skipped.Count;
    }

    private static bool Joins(MeaningProgram program, int at, IReadOnlySet<int> blocks, IReadOnlySet<int> entered)
    {
        var first = program.Operations[at];

        return at + 1 < program.Operations.Count
               && first.Control.Successors.Count == 0
               && !RecoveredOperations.LeavesWalk(first)
               && !blocks.Contains(at + 1)
               && !entered.Contains(at + 1);
    }

    private string ChainKey(MeaningProgram program, int at, int count)
    {
        return string.Join("&", Enumerable.Range(at, count).Select(step => KindKeyOf(program, step)));
    }

    private bool IsRecorded(MeaningProgram program)
    {
        if (_executor is null)
            throw new EmissionException("No routine was declared for the executed positions and nothing runs a "
                + "record.");

        var words = _executeWords
                    ?? throw new EmissionException("No random values were chosen for the executed records.");

        var (salt, multiplier, bits, positions) = PlanPositions(program);
        var sealedKey = _locked.PartOf(program.Id) is null ? 0 : StagedKeyBytes.RecordKey(_locked, program);
        List<(long Key, long[] Words)> records = [];
        List<long> executedPositions = [];
        var added = _newKinds.Count;
        try
        {
            foreach (var (at, count) in _patterns.Runs(FindSequence(program)))
            {
                var kind = KindOf(program, at, count);
                var body = kind.Bodies[(int)(words.Next() % (ulong)kind.Bodies.Count)];
                List<long> logical = [];
                for (var step = at; step < at + count; step++)
                    logical.AddRange(RecordOf(program, positions, step, body));

                var physical = new long[kind.Words];
                for (var field = 0; field < logical.Count; field++)
                {
                    var place = kind.Flow.Place(field);
                    if (place >= 0) physical[body.Order[place]] = logical[field];
                }

                records.Add((positions[at] ^ salt, LockWords(physical, sealedKey)));
                executedPositions.Add(positions[at]);
            }
        }
        catch (Exception refused) when (refused is EmissionException or FormCompositionException
                                           or InvalidOperationException or NotSupportedException
                                           or KeyNotFoundException or ArgumentException)
        {
            for (var at = _newKinds.Count - 1; at >= added; at--)
            {
                var kind = _newKinds[at];
                _kinds.Remove(kind.Key);
                foreach (var body in kind.Bodies)
                    if (body.Handler is { } handler)
                        _build.Target.Withdraw(handler);

                _newKinds.RemoveAt(at);
            }

            return false;
        }

        var executed = _build.Target.DeclareRoutine(ExecutesOneRoutine + program.Id, WordMasks.Word, [WordMasks.Word]);
        _tablesPending.Add(new ExecutedTable(program, executed, salt, multiplier, bits, sealedKey, records));

        foreach (var operation in program.Operations) _tally.RecordOperation(operation.Effect);

        RegisterPositionRoutine([.. executedPositions.Distinct()], executed);

        return true;
    }

    private (long Salt, ulong Multiplier, int Bits, long[] Positions) PlanPositions(MeaningProgram program)
    {
        var words = _executeWords
                    ?? throw new EmissionException("No random values were chosen for the executed records.");

        var ended = Ends();
        var entered = ExecutedRecords.Entered(program);
        var bits = System.Numerics.BitOperations.Log2(
            (uint)ExecutedRecords.TableWords(program.Operations.Count, entered.Count));
        var positions = new long[program.Operations.Count];
        foreach (var at in entered) positions[at] = PositionOf(at);

        HashSet<int> taken = [];
        long salt;
        ulong multiplier;
        do
        {
            salt = unchecked((long)(words.Next() >> 1));
            multiplier = words.Next() | 1UL;
            taken.Clear();
        }
        while (!Separated(salt, multiplier));

        for (var at = 0; at < positions.Length; at++)
        {
            if (entered.Contains(at)) continue;

            long chosen;
            do chosen = unchecked((long)(words.Next() >> 2));
            while (chosen == ended || !taken.Add(ExecutedTable.Entry(chosen ^ salt, multiplier, bits)));

            positions[at] = chosen;
        }

        return (salt, multiplier, bits, positions);

        bool Separated(long chosenSalt, ulong chosenMultiplier)
        {
            foreach (var at in entered)
                if (!taken.Add(ExecutedTable.Entry(positions[at] ^ chosenSalt, chosenMultiplier, bits)))
                    return false;

            return true;
        }
    }

    private void CommitRecords()
    {
        foreach (var kind in _newKinds)
            if (kind.Steps.Count > 1)
                _tally.RecordPassed(kind.Flow.Forwards.Count, kind.Flow.Skipped.Count);

        _tables.AddRange(_tablesPending);
        _tablesPending.Clear();
        _newKinds.Clear();
    }

    private void RecordsRefused()
    {
        foreach (var kind in _newKinds) _kinds.Remove(kind.Key);

        _newKinds.Clear();
        _tablesPending.Clear();
    }

    private ExecutedKind KindOf(MeaningProgram program, int at, int count)
    {
        for (var step = at; step < at + count; step++)
            if (program.Operations[step] is
                { Effect: MeaningEffect.Cross, HostCall: Boundaries.BindsRegion or Boundaries.BindsRegionFromText }
                && _locked.PartOf(program.Id) is not null)
                throw new EmissionException(
                    "A sealed program's records are read under a key that a bound candidate provides. A host call that "
                    + "binds a candidate would be read before its key exists.");

        var flow = Flowed(program, at, count, true);
        var key = ChainKey(program, at, count) + flow.Tag;
        if (_kinds.TryGetValue(key, out var known)) return known;

        if (flow.Forwarding && !Roomy())
        {
            flow = Flowed(program, at, count, false);
            key = ChainKey(program, at, count) + flow.Tag;
            if (_kinds.TryGetValue(key, out known)) return known;
        }

        if (_execution.Widest is { } widest
            && _kinds.Values.Sum(kind => kind.Bodies.Count) + _execution.Bodies > widest)
            throw new EmissionException(
                $"The build allows at most {widest} kinds but this program would exceed that limit.");

        var last = program.Operations[at + count - 1];
        var resumes = ExecutedRecords.Resumed(program, at);
        var owner = Enumerable.Range(at, count).Any(step => Owned(program.Operations[step]))
                    || (resumes is not null && Owned(resumes))
            ? program
            : null;
        List<MeaningOp> steps = [];
        List<int> stated = [];
        for (var step = at; step < at + count; step++)
        {
            steps.Add(owner is not null ? program.Operations[step] : Template(program.Operations[step]));
            stated.Add(step);
        }

        var written = new ExecutedKind(
            key,
            steps,
            stated,
            flow,
            at == 0 ? program : null,
            last.Effect is MeaningEffect.Return && _collects ? program : null,
            owner,
            resumes);

        _kinds[key] = written;
        _newKinds.Add(written);
        var bodies = count > 1 ? PatternBodies() : _execution.Bodies;
        for (var body = 0; body < bodies; body++)
        {
            var chosen = new ExecutedBody(NextNumber(), ShuffleOrder(flow.Words));
            written.Bodies.Add(chosen);
            chosen.Handler = WriteKindHandler(written, chosen);
        }

        return written;
    }

    private int PatternBodies()
    {
        if (_execution.Bodies <= 1) return 1;

        var words = _executeWords
                    ?? throw new EmissionException("No random values were chosen for the executed records.");

        return 1 + (int)(words.Next() % (ulong)(_execution.Bodies - 1));
    }

    private string KindKeyOf(MeaningProgram program, int at)
    {
        var operation = program.Operations[at];
        var begins = at == 0 ? program : null;
        var returning = operation.Effect is MeaningEffect.Return && _collects ? program : null;
        var resumes = ExecutedRecords.Resumed(program, at);
        var owned = Owned(operation) || (resumes is not null && Owned(resumes));

        return KeyOf(operation, begins, returning)
               + (operation.Effect is MeaningEffect.Cross or MeaningEffect.Raise
                   ? "|" + _build.Variant.SlotOf(at)
                   : string.Empty)
               + (operation.Effect is not MeaningEffect.Raise
                   ? string.Empty
                   : operation.Operands[0].Lifetime is LifetimeClass.Constant
                       ? "|raises" + operation.Operands[0].Bits.ToString(System.Globalization.CultureInfo.InvariantCulture)
                       : "|raises-held" + Flags(operation.LocatableArguments))
               + (operation.Effect is MeaningEffect.Invoke
                   ? $"|calls{operation.Callee?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "-"}"
                     + $"|by{operation.EnteredBy?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "-"}"
                   : string.Empty)
               + (resumes is null ? string.Empty : $"|resumes{(resumes.Result is null ? "-" : "r")}{SuccessorShape(resumes)}")
               + (resumes is { Filtering: true } ? "|resumes-a-filter" : string.Empty)
               + (operation.Filtering ? "|filtering" : string.Empty)
               + (owned ? $"|in{program.Id}@{at}" : string.Empty);
    }

    private static MeaningOp Template(MeaningOp operation)
    {
        return new MeaningOp
        {
            Effect = operation.Effect,
            Operands = operation.Operands,
            Result = operation.Result,
            Relation = operation.Relation,
            ConvertsTo = operation.ConvertsTo,
            ReadsSigned = operation.ReadsSigned,
            Control = operation.Control,
            HostCall = operation.HostCall,
            HostObjectArguments = operation.HostObjectArguments,
            ReturnsHostValue = operation.ReturnsHostValue,
            LocatableArguments = operation.LocatableArguments,
            LocatableResult = operation.LocatableResult,
            CanFault = operation.CanFault,
            Callee = operation.Callee,
            EnteredBy = operation.EnteredBy,
            Filtering = operation.Filtering
        };
    }

    private long NextNumber()
    {
        if (_execution.Canonical) return ++_numbered;

        var words = _executeWords
                    ?? throw new EmissionException("No random values were chosen for the executed records.");

        long number;
        do number = unchecked((long)words.Next());
        while (number == 0 || _kinds.Values.Any(kind => kind.Bodies.Any(body => body.Number == number)));

        return number;
    }

    private int[] ShuffleOrder(int length)
    {
        var words = _executeWords
                    ?? throw new EmissionException("No random values were chosen for the executed records.");

        var order = new int[length];
        for (var field = 0; field < length; field++) order[field] = field;

        for (var field = length - 1; field > 1; field--)
        {
            var with = 1 + (int)(words.Next() % (ulong)field);
            (order[field], order[with]) = (order[with], order[field]);
        }

        return order;
    }

    private static string KeyOf(MeaningOp operation, MeaningProgram? begins, MeaningProgram? returning)
    {
        var converted = operation.ConvertsTo is { } type
            ? $"{type.Bits}{type.IsSigned}{type.IsFloating}{type.IsReference}"
            : "-";

        var crossed = operation.Effect is MeaningEffect.Cross
            ? string.Join(
                ';',
                operation.HostCall ?? "-",
                Flags(operation.HostObjectArguments),
                operation.ReturnsHostValue?.ToString() ?? "-",
                Flags(operation.LocatableArguments),
                operation.LocatableResult,
                operation.CanFault,
                string.Concat(operation.Operands.Select(operand => TypeKey(operand.Type))),
                operation.Result is { } returned ? TypeKey(returned.Type) : "-")
            : "-";

        return string.Join(
            '|',
            operation.Effect,
            operation.Relation?.ToString() ?? "-",
            operation.ReadsSigned,
            operation.Operands.Count,
            operation.Result is null ? "n" : "r",
            converted,
            SuccessorShape(operation),
            crossed,
            begins?.Id.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "-",
            returning?.Id.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "-");
    }

    private static bool Owned(MeaningOp operation)
    {
        return operation.EnclosingRegion is not null || operation.Handler is not null || operation.Resumption is not null
               || operation.Enters is not null
               || operation.Effect is MeaningEffect.Accept or MeaningEffect.Enter or MeaningEffect.Leave
                   or MeaningEffect.Hold or MeaningEffect.Suspend;
    }

    private static string SuccessorShape(MeaningOp operation)
    {
        return string.Concat(operation.Control.Successors.Select(successor =>
            successor.Condition is null ? "u" : successor.WhenSet ? "s" : "c"));
    }

    private static string Flags(IReadOnlyList<bool>? flags)
    {
        return flags is null ? "-" : string.Concat(flags.Select(flag => flag ? '1' : '0'));
    }

    private static string TypeKey(MeaningType type)
    {
        return $"{type.Bits}{(type.IsSigned ? 's' : 'u')}{(type.IsFloating ? 'f' : 'i')}{(type.IsReference ? 'r' : 'w')},";
    }

    private long[] RecordOf(MeaningProgram program, long[] positions, int at, ExecutedBody body)
    {
        var operation = program.Operations[at];
        var words = new long[ExecutedRecords.Length(program, at)];
        words[ExecutedRecords.Head] = body.Number;
        if (ExecutedRecords.Resumed(program, at) is { } invocation)
        {
            if (invocation.Result is { } returned)
            {
                var placement = Placement(returned);
                words[ExecutedRecords.ResumedClass(operation)] = placement.Where;
                words[ExecutedRecords.ResumedWord(operation)] = placement.At;
            }

            var resumedCondition = 0;
            for (var successor = 0; successor < invocation.Control.Successors.Count; successor++)
            {
                var (destination, conditionValue, _) = invocation.Control.Successors[successor];
                if (conditionValue is not null)
                {
                    var placement = Placement(conditionValue);
                    var classAt = ExecutedRecords.ResumedConditionClass(operation, invocation, resumedCondition++);
                    words[classAt] = placement.Where;
                    words[classAt + 1] = placement.At;
                }

                words[ExecutedRecords.ResumedDestination(operation, invocation, successor)] = positions[destination];
            }
        }

        for (var operand = 0; operand < operation.Operands.Count; operand++)
            WriteWord(words, operand, Placement(operation.Operands[operand]));

        if (operation.Result is { } result)
            WriteWord(words, ExecutedRecords.ResultValue(operation), Placement(result));

        var condition = 0;
        foreach (var (_, conditionValue, _) in operation.Control.Successors)
            if (conditionValue is not null)
                WriteWord(words, ExecutedRecords.ConditionValue(operation, condition++), Placement(conditionValue));

        words[ExecutedRecords.Next(operation)] = at + 1 < positions.Length ? positions[at + 1] : 0;
        for (var successor = 0; successor < operation.Control.Successors.Count; successor++)
            words[ExecutedRecords.Destination(operation, successor)] =
                positions[operation.Control.Successors[successor].Target];

        return words;
    }

    private long[] LockWords(long[] words, long key)
    {
        if (key == 0) return words;

        var sealedWords = new long[words.Length];
        for (var field = 0; field < words.Length; field++)
            sealedWords[field] = words[field] ^ unchecked(key * Spread(field));

        return sealedWords;
    }

    private long Spread(int field)
    {
        return Mask(Spreading + field) | 1L;
    }

    private static void WriteWord(long[] words, int value, HostPlacement placement)
    {
        words[ExecutedRecords.ClassOf(value)] = placement.Where;
        words[ExecutedRecords.WordOf(value)] = placement.At;
    }

    private ApiMethod WriteKindHandler(ExecutedKind kind, ExecutedBody body)
    {
        var target = _build.Target;
        var handler = target.DeclareRoutine(
            HandlesRoutine + _handlersDeclared++, WordMasks.Word, [WordMasks.Word, WordMasks.Word, WordMasks.Word]);

        var arguments = target.Begin(handler);
        var record = arguments[0];
        var at = arguments[1];
        var key = arguments[2];
        var writing = _writing;
        var filtering = _inFilter;
        _writing = kind.Begins ?? kind.Returning ?? kind.Owner;
        try
        {
            var fields = ReadCell(record, key, kind, body);
            _executing = (record, key, kind.Steps[0], 0, fields);
            if (kind.Begins is not null) ReadInputs();
            if (kind.Resumes is { } invocation) ResumeFromRecord(kind, invocation, at);

            _flow = kind.Flow;
            _produced.Clear();
            var offset = 0;
            for (var step = 0; step < kind.Steps.Count; step++)
            {
                var template = kind.Steps[step];
                _step = step;
                _executing = (record, key, template, offset, fields);
                _inFilter = template.Filtering;
                if (template.Effect is MeaningEffect.Raise)
                {
                    RaiseFromRecord(template, kind.At[step], at);
                }
                else
                {
                    WriteOperation(template, kind.At[step]);
                    WriteUnlock(template);
                    if (step + 1 == kind.Steps.Count)
                    {
                        if (template.Effect is not MeaningEffect.Return) WriteLanding(template);

                        target.Return(
                            template.Effect is MeaningEffect.Return or MeaningEffect.Invoke
                                ? target.Constant(WordMasks.Word, Ends())
                                : at);
                    }
                }

                offset += ExecutedRecords.Length(template)
                          + (step == 0 && kind.Resumes is { } resumed ? ExecutedRecords.ResumedLength(resumed) : 0);
            }

            target.End();
        }
        catch (Exception refused) when (refused is EmissionException or FormCompositionException
                                           or InvalidOperationException or NotSupportedException
                                           or KeyNotFoundException or ArgumentException)
        {
            if (target.CurrentRoutine is { } open) target.Withdraw(open);

            throw;
        }
        finally
        {
            _executing = null;
            _flow = null;
            _writing = writing;
            _inFilter = filtering;
        }

        return handler;
    }

    private IReadOnlyList<MeaningValue> ReadCell(MeaningValue record, MeaningValue key, ExecutedKind kind, ExecutedBody body)
    {
        var target = _build.Target;
        var turn = _rotating
            ? target.Compute(
                MeaningEffect.Xor,
                WordMasks.Word,
                [RecordRead(Offset(record, kind.Words)), target.Constant(WordMasks.Word, Mask(RotationField))])
            : null;

        var held = new MeaningValue[kind.Words];
        var fields = new MeaningValue[kind.Flow.Logical];
        fields[ExecutedRecords.Head] = target.Constant(WordMasks.Word, body.Number);
        for (var field = 1; field < kind.Flow.Logical; field++)
        {
            var place = kind.Flow.Place(field);
            if (place < 0) continue;

            var at = body.Order[place];
            held[at] = RecordRead(Offset(record, at));
            var unmasked = UnlockWord(
                target.Compute(MeaningEffect.Xor, WordMasks.Word, [held[at], target.Constant(WordMasks.Word, Mask(at))]),
                key,
                at);

            fields[field] = turn is null
                ? unmasked
                : target.Compute(MeaningEffect.Xor, WordMasks.Word, [unmasked, RotateWord(turn, at)]);
        }

        if (turn is null) return fields;

        var next = target.Compute(MeaningEffect.Add, WordMasks.Word, [turn, target.Constant(WordMasks.Word, _rotationStep)]);
        for (var at = 1; at < kind.Words; at++)
            RecordWrite(
                Offset(record, at),
                target.Compute(
                    MeaningEffect.Xor,
                    WordMasks.Word,
                    [held[at], target.Compute(MeaningEffect.Xor, WordMasks.Word, [RotateWord(turn, at), RotateWord(next, at)])]));

        RecordWrite(
            Offset(record, kind.Words),
            target.Compute(MeaningEffect.Xor, WordMasks.Word, [next, target.Constant(WordMasks.Word, Mask(RotationField))]));

        return fields;
    }

    private MeaningValue Offset(MeaningValue record, int field)
    {
        var target = _build.Target;

        return target.Compute(MeaningEffect.Add, WordMasks.Word, [record, target.Constant(WordMasks.Word, field)]);
    }

    private MeaningValue RotateWord(MeaningValue turn, int field)
    {
        var target = _build.Target;

        return target.Compute(
            MeaningEffect.Multiply, WordMasks.Word, [turn, target.Constant(WordMasks.Word, RotationSpread(field))]);
    }

    private long RotationSpread(int field)
    {
        return Mask(Turning + field) | 1L;
    }

    private void ResumeFromRecord(ExecutedKind kind, MeaningOp invocation, MeaningValue at)
    {
        var target = _build.Target;
        var bounced = Bouncing();
        var arrived = target.Label();
        target.GoToWhen(
            target.Compare(
                MeaningRelation.Equal, target.Read(bounced.Returned), target.Constant(WordMasks.Word, 0)),
            true,
            arrived);

        target.Write(bounced.Returned, target.Constant(WordMasks.Word, 0));

        // Read the result of the filter's call before restoring the record that holds the filter. It is at the top of
        // the nesting.
        MeaningValue? returned = null;
        if (invocation.Filtering)
        {
            if (invocation.Result is not null) returned = ResultAt(at);

            WriteFilterReturn();
        }

        var filtering = _inFilter;
        _inFilter = invocation.Filtering;
        WriteUnwind(ReceiversOf(invocation), kind.At[0] - 1);
        _inFilter = filtering;
        if (invocation.Result is not null)
        {
            returned ??= ResultAt(at);
            var holds = Placements().StoreRoutine();
            var named = RecordWord(ExecutedRecords.ResumedClass(kind.Steps[0]));
            var word = RecordWord(ExecutedRecords.ResumedWord(kind.Steps[0]));
            target.Call(holds, [named, word, WriteFaultStore(returned, holds, named, word)]);
        }

        var lands = Family(Requirement.Control, StoresPosition, Threaded)[PositionRoutines.Land];
        var successors = invocation.Control.Successors;
        var condition = 0;
        for (var successor = 0; successor < successors.Count; successor++)
        {
            var destination = RecordWord(ExecutedRecords.ResumedDestination(kind.Steps[0], invocation, successor));
            if (successors[successor].Condition is null)
            {
                target.Call(lands, [destination]);
                target.Return(at);
                target.Mark(target.Label());

                break;
            }

            var classAt = ExecutedRecords.ResumedConditionClass(kind.Steps[0], invocation, condition++);
            var holds = BranchCondition(RecordFind(classAt, classAt + 1), successors[successor].WhenSet);
            var skipped = target.Label();
            target.GoToWhen(holds, false, skipped);
            target.Call(lands, [destination]);
            target.Return(at);
            target.Mark(skipped);
        }

        target.Mark(arrived);
    }

    private MeaningValue ResultAt(MeaningValue at)
    {
        return Serving<IActivationForm>(Requirement.Activation).WriteResult(
            Family(Requirement.Activation, ActivationRecords, null)[ActivationRoutines.TakeResult],
            Family(Requirement.Store, AddressableLocations, null),
            at,
            _build.Target,
            _build.Description.Of(Requirement.Activation).Parameters);
    }

    private void RaiseFromRecord(MeaningOp template, int position, MeaningValue at)
    {
        var target = _build.Target;
        var lands = Family(Requirement.Control, StoresPosition, Threaded)[PositionRoutines.Land];
        var successors = template.Control.Successors;
        var condition = 0;
        for (var successor = 0; successor < successors.Count; successor++)
        {
            var destination = RecordWord(ExecutedRecords.Destination(template, successor));
            if (successors[successor].Condition is null)
            {
                target.Call(lands, [destination]);
                target.Return(at);

                return;
            }

            var holds = BranchCondition(
                RecordValue(ExecutedRecords.ConditionValue(template, condition++)), successors[successor].WhenSet);
            var raised = target.Label();
            target.GoToWhen(holds, false, raised);
            target.Call(lands, [destination]);
            target.Return(at);
            target.Mark(raised);
        }

        RaiseOperation(template, position);
        target.Mark(target.Label());
        target.Return(target.Constant(WordMasks.Word, Ends()));
    }

    private void WriteLanding(MeaningOp template)
    {
        var target = _build.Target;
        var lands = Family(Requirement.Control, StoresPosition, Threaded)[PositionRoutines.Land];
        var successors = template.Control.Successors;
        var done = target.Label();
        var condition = 0;
        for (var successor = 0; successor < successors.Count; successor++)
        {
            var destination = RecordWord(ExecutedRecords.Destination(template, successor));
            if (successors[successor].Condition is null)
            {
                target.Call(lands, [destination]);
                target.GoTo(done);

                continue;
            }

            var holds = BranchCondition(
                RecordValue(ExecutedRecords.ConditionValue(template, condition++)), successors[successor].WhenSet);
            var skipped = target.Label();
            target.GoToWhen(holds, false, skipped);
            target.Call(lands, [destination]);
            target.GoTo(done);
            target.Mark(skipped);
        }

        if (successors.Count == 0 || successors[^1].Condition is not null)
            target.Call(lands, [RecordWord(ExecutedRecords.Next(template))]);

        target.Mark(done);
    }

    private MeaningValue RecordWord(int field)
    {
        var (_, _, _, offset, fields) = _executing
                                        ?? throw new EmissionException(
                                            "No record is being executed.");

        return fields[offset + field];
    }

    private MeaningValue UnlockWord(MeaningValue word, MeaningValue key, int field)
    {
        var target = _build.Target;
        var spread = target.Compute(
            MeaningEffect.Multiply, WordMasks.Word, [key, target.Constant(WordMasks.Word, Spread(field))]);

        return target.Compute(MeaningEffect.Xor, WordMasks.Word, [word, spread]);
    }

    private MeaningValue RecordValue(int value)
    {
        if (Forwarded(value) is { } arguments) return arguments;

        return RecordFind(ExecutedRecords.ClassOf(value), ExecutedRecords.WordOf(value));
    }

    private MeaningValue RecordFind(int classField, int wordField)
    {
        var finds = Placements().FindRoutine();
        var named = RecordWord(classField);
        var at = RecordWord(wordField);

        return UncarryWord(
            _build.Target.Call(finds, [named, at])
            ?? throw new EmissionException("The placement find routine returned no value."),
            finds,
            named,
            at);
    }

    private void RecordPut(MeaningOp operation, MeaningValue word)
    {
        if (ToHost(word)) return;

        var value = ExecutedRecords.ResultValue(operation);
        var holds = Placements().StoreRoutine();
        var named = RecordWord(ExecutedRecords.ClassOf(value));
        var at = RecordWord(ExecutedRecords.WordOf(value));
        _build.Target.Call(holds, [named, at, WriteFaultStore(word, holds, named, at)]);
    }

    private MeaningValue RecordRead(MeaningValue address)
    {
        var target = _build.Target;

        var finds = Placements().FindRoutine();
        var named = target.Constant(WordMasks.Word, StoredClasses.Ordinal(LifetimeClass.Constant));

        return UncarryWord(
            target.Call(finds, [named, address])
            ?? throw new EmissionException("The placement find routine returned no value."),
            finds,
            named,
            address);
    }

    private void RecordWrite(MeaningValue address, MeaningValue word)
    {
        var target = _build.Target;
        var holds = Placements().StoreRoutine();
        var named = target.Constant(WordMasks.Word, StoredClasses.Ordinal(LifetimeClass.Constant));
        target.Call(holds, [named, address, WriteFaultStore(word, holds, named, address)]);
    }

    private MeaningValue WriteFaultStore(MeaningValue word, ApiMethod routine, MeaningValue first, MeaningValue? second = null)
    {
        return StoreSite.Carry(
            _build.Target,
            Family(Requirement.Store, AddressableLocations, null)[StoreRoutines.Write],
            word,
            routine,
            StoredWords.Site(_build.Target, first, second));
    }

    private MeaningValue UncarryWord(MeaningValue carried, ApiMethod routine, MeaningValue first, MeaningValue? second = null)
    {
        return StoreSite.Uncarry(
            _build.Target,
            Family(Requirement.Store, AddressableLocations, null)[StoreRoutines.Write],
            carried,
            routine,
            StoredWords.Site(_build.Target, first, second));
    }

    private PlacementRoutines Placements()
    {
        return _placements
               ?? throw new EmissionException(
                   "No placement routine was declared.");
    }

    private long Mask(int field)
    {
        return unchecked((long)SeededRandom.Hash(_maskSeed, (ulong)field));
    }

    private void WriteExecution()
    {
        if (_executor is not { } executor) return;

        var target = _build.Target;
        if (_tables.Count == 0)
        {
            target.Begin(executor);
            EngineRefusal.Raise(target, EngineRefusal.KeyBytesKindMismatch);
            target.End();

            return;
        }

        var turns = _rotating ? 1 : 0;
        var top = (_lockedAt.Count > 0 ? _lockedAt.Values.Min() : Constants() - _literals.Count) - 1;
        var tables = _tables.Sum(table => table.Words);
        var words = _tables.Sum(table => table.Records.Sum(record => record.Words.Length + turns));
        var floor = top - tables - words + 1;
        if (floor < 0)
            throw new EmissionException(
                $"The executed records need {tables + words} locations in the constant class but only {top + 1} are "
                + "available below the sealed numbers.");

        var run = new long[tables + words];
        var chosen = _executeWords
                    ?? throw new EmissionException("No random values were chosen for the executed records.");
        for (var entry = 0; entry < tables; entry++) run[entry] = unchecked((long)chosen.Next());

        var next = tables;
        var tableAt = 0;
        foreach (var table in _tables)
        {
            foreach (var (key, record) in table.Records)
            {
                run[tableAt + table.Entry(key)] = (floor + next) ^ Mask(TableField);
                var turn = _rotating ? unchecked((long)chosen.Next()) : 0;
                run[next] = record[ExecutedRecords.Head] ^ Mask(ExecutedRecords.Head);
                for (var field = 1; field < record.Length; field++)
                    run[next + field] = record[field] ^ Mask(field) ^ unchecked(turn * RotationSpread(field));

                if (_rotating) run[next + record.Length] = turn ^ Mask(RotationField);

                next += record.Length + turns;
            }

            WriteProgram(table, executor, floor + tableAt);
            tableAt += table.Words;
        }

        var laying = target.DeclareRoutine(RecordsRoutine, null, []);
        target.Begin(laying);
        Related().PutRun(target, LifetimeClass.Constant, floor, run);
        target.Return(null);
        target.End();
        _fillers.Add(laying);

        WriteExecutor(executor);
    }

    private void WriteProgram(ExecutedTable table, ApiMethod executor, long tableAt)
    {
        var target = _build.Target;
        var position = target.Begin(table.Routine)[0];
        var key = table.LockedKey == 0
            ? target.Constant(WordMasks.Word, 0)
            : RecordRead(target.Constant(
                WordMasks.Word,
                _lockedAt.TryGetValue((table.Program.Id, table.LockedKey), out var keyAt)
                    ? keyAt
                    : throw new EmissionException(
                        "A sealed program's records are read under a key but no location holds the key.")));

        var entry = target.Compute(
            MeaningEffect.ShiftRight,
            WordMasks.Word,
            [
                target.Compute(
                    MeaningEffect.Multiply,
                    WordMasks.Word,
                    [
                        target.Compute(
                            MeaningEffect.Xor, WordMasks.Word, [position, target.Constant(WordMasks.Word, table.Salt)]),
                        target.Constant(WordMasks.Word, unchecked((long)table.Multiplier))
                    ]),
                target.Constant(WordMasks.Word, 64 - table.Bits)
            ]);

        var found = RecordRead(target.Compute(
            MeaningEffect.Add, WordMasks.Word, [target.Constant(WordMasks.Word, tableAt), entry]));
        var record = target.Compute(
            MeaningEffect.Xor, WordMasks.Word, [found, target.Constant(WordMasks.Word, Mask(TableField))]);
        target.Return(target.Call(executor, [record, position, key]));
        target.End();
    }

    private void WriteExecutor(ApiMethod executor)
    {
        var target = _build.Target;
        var arguments = target.Begin(executor);
        var record = arguments[0];
        var at = arguments[1];
        var key = arguments[2];
        var head = UnlockWord(
            target.Compute(
                MeaningEffect.Xor,
                WordMasks.Word,
                [RecordRead(record), target.Constant(WordMasks.Word, Mask(ExecutedRecords.Head))]),
            key,
            ExecutedRecords.Head);

        List<ExecutedBody> bodies = [.. _kinds.Values.SelectMany(kind => kind.Bodies).OrderBy(body => body.Number)];
        List<(long Number, EngineLabel Lands)> arms = [];
        foreach (var body in bodies) arms.Add((body.Number, target.Label()));

        var unknown = target.Label();
        new DispatchTree(new WordStream(_build.Variant.Seed, Executing ^ Dispatching)).Write(target, head, arms, unknown);
        for (var arm = 0; arm < bodies.Count; arm++)
        {
            target.Mark(arms[arm].Lands);
            var handler = bodies[arm].Handler
                          ?? throw new EmissionException("A kind has no body.");
            target.Return(target.Call(handler, [record, at, key]));
        }

        target.Mark(unknown);
        EngineRefusal.Raise(target, EngineRefusal.KeyBytesKindMismatch);
        target.End();
    }
}
