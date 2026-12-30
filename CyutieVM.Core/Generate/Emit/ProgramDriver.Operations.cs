using CyutieVM.Core.Generate.Emit.Host;
using CyutieVM.Core.Generate.Executed;
using CyutieVM.Core.Generate.Forms.Routines;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Providers.Boundary;
using CyutieVM.Core.Generate.Providers.Store;
using CyutieVM.Core.Generate.Providers.Suspension;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Emit;

internal sealed partial class ProgramDriver
{
    private void WriteOperation(MeaningOp operation, int position)
    {
        switch (operation.Effect)
        {
            case MeaningEffect.Add:
            case MeaningEffect.Subtract:
            case MeaningEffect.Multiply:
            case MeaningEffect.Divide:
            case MeaningEffect.Remainder:
            case MeaningEffect.And:
            case MeaningEffect.Or:
            case MeaningEffect.Xor:
            case MeaningEffect.Complement:
            case MeaningEffect.ShiftLeft:
            case MeaningEffect.ShiftRight:
            case MeaningEffect.Select:
                WriteCompute(operation);

                return;

            case MeaningEffect.Convert:
                WriteConvert(operation);

                return;

            case MeaningEffect.Compare:
                WriteCompare(operation);

                return;

            case MeaningEffect.Read:
            {
                if (operation.Operands.Count != 1)
                    throw new EmissionException(
                        "A read names the one address it reads from and this one declares "
                        + $"{operation.Operands.Count} operands.");
                if (Reached(operation.Operands[0]))
                    throw new EmissionException(
                        "A read names a location the program reaches as the address it reads from but the drive reads "
                        + "only through an address a value contains.");

                var loaded = ReadCell(Words(operation)[0]);
                Trace(EngineTrace.ReadCompleted, loaded);
                Put(operation, loaded);

                return;
            }

            case MeaningEffect.Write:
                DriveProgram(operation);

                return;

            case MeaningEffect.Allocate:
                Put(operation, ReadAllocation(operation));

                return;

            case MeaningEffect.Release:
                CheckRelease(operation);

                return;

            case MeaningEffect.Invoke:
                WriteInvoke(operation, position);

                return;

            case MeaningEffect.Return when operation.Filtering:
                WriteVerdict(operation);

                return;

            case MeaningEffect.Return:
            {
                var result = operation.Operands.Count > 0 ? Words(operation)[0] : null;

                Serving<IActivationForm>(Requirement.Activation).WriteReturn(
                    Family(Requirement.Activation, ActivationRecords, null),
                    Family(Requirement.Store, AddressableLocations, null),
                    result,
                    _build.Target.Constant(WordMasks.Word, _writing is { } named ? NameOf(named.Id) : 0),
                    _build.Target,
                    _build.Description.Of(Requirement.Activation).Parameters);

                return;
            }

            case MeaningEffect.Cross:
                WriteCross(operation, position);

                return;

            case MeaningEffect.Raise:
                RaiseOperation(operation, position);

                return;

            case MeaningEffect.Distinguish:
            {
                if (_traces is not null) Trace(EngineTrace.Distinguishing, WordOf(operation, 0));

                var returned = Serving<IIdentityForm>(Requirement.Identity).WriteDistinguish(
                    Family(Requirement.Identity, DistinguishesReferences, null),
                    ResolveOperands(operation),
                    _build.Target,
                    _build.Description.Of(Requirement.Identity).Parameters);
                Trace(EngineTrace.Distinguished, returned);
                Put(operation, returned);

                return;
            }

            case MeaningEffect.Ready:
                Put(
                    operation,
                    Serving<IReadinessForm>(Requirement.Readiness).WriteReady(
                        Family(Requirement.Readiness, StagesRegions, null),
                        ResolveOperands(operation),
                        _build.Target,
                        _build.Description.Of(Requirement.Readiness).Parameters));

                return;

            case MeaningEffect.Resume:
                Serving<ISuspensionForm>(Requirement.Suspension).WriteResume(
                    Family(Requirement.Suspension, Resumable, null),
                    Words(operation)[0],
                    _build.Target,
                    _build.Description.Of(Requirement.Suspension).Parameters);

                return;

            case MeaningEffect.Accept:
                WriteAccept(operation, position);

                return;

            case MeaningEffect.Enter:
                WriteEnter(operation);

                return;

            case MeaningEffect.Leave:
                WriteLeave(operation, position);

                return;

            case MeaningEffect.Hold:
                WriteHold(operation);

                return;

            case MeaningEffect.Suspend:
                WriteSuspend(operation, position);

                return;

            default:
                throw new EmissionException($"No writer surface writes {operation.Effect}.");
        }
    }

    private MeaningValue? WriteRedirect(MeaningOp operation, int position)
    {
        if (operation.Control.Successors.Count == 0) return null;

        var chosen = _build.Description.Of(Requirement.Control);
        var form = Serving<IControlForm>(Requirement.Control);
        var slot = _build.Variant.SlotOf(position);
        var goes = Family(Requirement.Control, Redirectable, slot);
        var keys = KeysOf(slot);
        var at = PositionOf(position);
        var successors = operation.Control.Successors;
        MeaningValue? reached = null;
        for (var which = 0; which < successors.Count; which++)
        {
            var (destination, condition, whenSet) = successors[which];
            if (condition is null)
            {
                if (which + 1 != successors.Count)
                    throw new EmissionException(
                        "An unconditional destination is taken when no condition contains and must be the last one an "
                        + $"operation declares. This one declares it at {which} of {successors.Count}.");

                if (reached is null)
                {
                    PutsPath(position, destination, null);
                    form.WriteGoTo(
                        goes[RedirectionRoutines.GoTo], at, PositionOf(destination), keys, _build.Target,
                        chosen.Parameters);
                }
                else
                {
                    var none = Otherwise(reached);
                    PutsPath(position, destination, none);
                    form.WriteGoToWhen(
                        goes[RedirectionRoutines.GoToWhen],
                        none,
                        at,
                        PositionOf(destination),
                        keys,
                        _build.Target,
                        chosen.Parameters);
                }

                return null;
            }

            var holds = BranchCondition(Operand(condition), whenSet);
            var landed = reached is null ? holds : WordMasks.Both(_build.Target, holds, Otherwise(reached));
            PutsPath(position, destination, landed);
            form.WriteGoToWhen(
                goes[RedirectionRoutines.GoToWhen],
                landed,
                at,
                PositionOf(destination),
                keys,
                _build.Target,
                chosen.Parameters);
            reached = reached is null ? holds : WordMasks.Either(_build.Target, reached, holds);
        }

        return reached;
    }

    private MeaningValue BranchCondition(MeaningValue condition, bool whenSet)
    {
        var any = IsSet(condition) is { } set
            ? WordMasks.Negated(_build.Target, Widen(set))
            : WordMasks.AnyBitSet(_build.Target, condition);

        return whenSet ? any : WordMasks.Not(_build.Target, any);
    }

    private MeaningValue Otherwise(MeaningValue reached)
    {
        return WordMasks.Not(_build.Target, WordMasks.AnyBitSet(_build.Target, reached));
    }

    private void WriteConvert(MeaningOp operation)
    {
        var type = operation.ConvertsTo
                   ?? throw new EmissionException(
                       "A conversion names the type it converts to and this one names none.");

        var words = CodedWords(operation);
        Put(operation, ConvertMasked(words, type) ?? Widen(_build.Target.Compute(MeaningEffect.Convert, type, words)));
    }

    private void WriteCompute(MeaningOp operation)
    {
        var words = CodedWords(operation);
        if (ComputeMasked(operation, words) is { } masked)
        {
            Put(operation, masked);

            return;
        }

        if (!ComputedEffects.IsSignDependent(operation.Effect))
        {
            Put(operation, _build.Target.Compute(operation.Effect, WordMasks.Word, words));

            return;
        }

        var read = ReadType(operation);
        Put(operation, Widen(_build.Target.Compute(operation.Effect, read, Read(words, read))));
    }

    private void WriteCompare(MeaningOp operation)
    {
        if (operation.Operands.Count != 2)
            throw new EmissionException(
                $"A relation reads two values and this one declares {operation.Operands.Count}.");

        var relation = operation.Relation
                       ?? throw new EmissionException("An operation compares and has no relation.");
        var masked = CodedWords(operation);
        if (CompareMasked(relation, masked, operation.ReadsSigned) is { } answer)
        {
            Put(operation, answer);

            return;
        }

        var words = Read(masked, ReadType(operation));
        var returned = _build.Target.Compare(relation, words[0], words[1]);

        Put(operation, Widen(returned));
    }

    private static MeaningType ReadType(MeaningOp operation)
    {
        return operation.ReadsSigned ? SignedWord : WordMasks.Word;
    }

    private IReadOnlyList<MeaningValue> Read(IReadOnlyList<MeaningValue> words, MeaningType at)
    {
        List<MeaningValue> read = [];
        foreach (var word in words)
            read.Add(word.Type.Equals(at) ? word : _build.Target.Compute(MeaningEffect.Convert, at, [word]));

        return read;
    }

    private MeaningValue ReadAllocation(MeaningOp operation)
    {
        if (operation.Operands.Count != 1)
            throw new EmissionException(
                $"An allocation has the one address a grant returned but this one declares {operation.Operands.Count} "
                + "values.");

        return Words(operation)[0];
    }

    private static void CheckRelease(MeaningOp operation)
    {
        if (operation.Operands.Count == 1) return;

        throw new EmissionException(
            $"A release frees the one value an allocation returned but this one declares {operation.Operands.Count} "
            + "values.");
    }

    private void WriteInvoke(MeaningOp operation, int position)
    {
        var chosen = _build.Description.Of(Requirement.Activation);
        var form = Serving<IActivationForm>(Requirement.Activation);
        var records = Family(Requirement.Activation, ActivationRecords, null);
        var resolved = ResolveOperands(operation);
        var bounced = Bouncing();
        var named = NameOfCallee(resolved);
        if (_bouncedRecord is { } recorded) _build.Target.Write(recorded, ReadCursor());
        if (operation.Filtering) FilterCalls();

        form.WriteInvoke(
            records,
            Family(Requirement.Store, AddressableLocations, null),
            resolved,
            ExtentOf(form, operation, chosen.Parameters),
            PointerCount(operation),
            _executing is { Template: var template }
                ? RecordWord(ExecutedRecords.Next(template))
                : _build.Target.Constant(WordMasks.Word, PositionOf(position + 1)),
            named,
            _build.Target,
            chosen.Parameters);

        _build.Target.Write(bounced.BouncedTo, named);
        if (_bouncedChain is { } chained)
            _build.Target.Write(chained, _build.Target.Constant(WordMasks.Word, HeadOf(ReceiversOf(operation))));

        _build.Target.Write(bounced.Bounced, _build.Target.Constant(WordMasks.Word, 1));
        StorePath(position);
    }

    private void StorePath(int position)
    {
        if (_paths is not { } plan || _pathReturn is not { } slots || !plan.Returns(position)) return;

        var target = _build.Target;
        var held = _nested ?? throw new EmissionException("No location was declared for how many programs a walk is inside.");
        var caller = target.Compute(
            MeaningEffect.Subtract, WordMasks.Word, [target.Read(held), target.Constant(WordMasks.Word, 1)]);

        plan.WriteReturn(target, slots, caller, position);
    }

    private void WriteResume(MeaningOp invocation, int position)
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
        var returnedTo = target.Constant(WordMasks.Word, PositionOf(position + 1));
        MeaningValue? returned = null;
        if (invocation.Filtering)
        {
            if (invocation.Result is not null)
                returned = Serving<IActivationForm>(Requirement.Activation).WriteResult(
                    Family(Requirement.Activation, ActivationRecords, null)[ActivationRoutines.TakeResult],
                    Family(Requirement.Store, AddressableLocations, null),
                    returnedTo,
                    target,
                    _build.Description.Of(Requirement.Activation).Parameters);

            WriteFilterReturn();
        }

        // The result of an encoded record is read at the position of the declaring operation. Use the invocation's own
        // position.
        var writing = _at;
        var filtering = _inFilter;
        _at = position;
        _inFilter = invocation.Filtering;
        WriteUnwind(ReceiversOf(invocation), position);
        if (invocation.Result is not null)
        {
            var chosen = _build.Description.Of(Requirement.Activation);
            Put(
                invocation,
                returned
                ?? Serving<IActivationForm>(Requirement.Activation).WriteResult(
                    Family(Requirement.Activation, ActivationRecords, null)[ActivationRoutines.TakeResult],
                    Family(Requirement.Store, AddressableLocations, null),
                    returnedTo,
                    target,
                    chosen.Parameters));
        }

        // Destinations are folded against the invocation's position. Control must be there before it is redirected.
        if (invocation.Control.Successors.Count > 0)
        {
            PutsControlAt(position);
            Forward(invocation, position, WriteRedirect(invocation, position));
            Stays(position);
        }

        _at = writing;
        _inFilter = filtering;
        target.Mark(arrived);
    }

    private MeaningValue NameOfCallee(MeaningOp invocation)
    {
        if (invocation.Callee is { } callee)
            return _build.Target.Constant(WordMasks.Word, NameOf(callee));

        return invocation.EnteredBy is { } names
            ? invocation.Operands[names]
            : throw new EmissionException(
                "An invocation enters the program it names or the one an operand of it names but this one names "
                + "neither.");
    }

    private int ExtentOf(IActivationForm form, MeaningOp invocation, FormParameters parameters)
    {
        if (invocation.Callee is not { } callee)
        {
            var bound = 0;
            foreach (var program in _programs.Values)
                bound = Math.Max(bound, form.ExtentOf(program, parameters));

            return bound;
        }

        return _programs.TryGetValue(callee, out var entered)
            ? form.ExtentOf(entered, parameters)
            : throw new EmissionException(
                $"Program {callee} was not given to this drive and the number of locations in its activation is "
                + "unknown.");
    }

    private int PointerCount(MeaningOp invocation)
    {
        if (invocation.Callee is not { } callee)
        {
            var widest = 0;
            foreach (var program in _programs.Values) widest = Math.Max(widest, program.AddressedPositions);

            return widest;
        }

        return _programs.TryGetValue(callee, out var entered)
            ? entered.AddressedPositions
            : throw new EmissionException(
                $"Program {callee} was not given to this drive and the number of positions its activation points into "
                + "is unknown.");
    }

    private void WriteCross(MeaningOp operation, int position)
    {
        if (operation.HostCall is { } named && _provided.TryGetValue(named, out var speaks))
        {
            WriteNamedHostCall(operation, position, speaks);

            return;
        }

        var chosen = _build.Description.Of(Requirement.Boundary);
        var slot = _build.Variant.SlotOf(position);
        var entering = operation.Enters is { } enters ? StoreEntry(operation, enters) : null;
        var taking = IsTakenHostCall(operation);
        SaveStack(taking);
        var site = taking ? GetHostCallStart(operation) : null;
        if (taking) _build.Target.Protect();

        var returned = entering is not null
            ? CrossedFakeFrameIn(operation, entering.Arguments, entering.At, entering.Named, position)
            : Serving<IBoundaryForm>(Requirement.Boundary).WriteCross(
                Family(Requirement.Boundary, ConvertsValues, slot),
                Family(Requirement.Boundary, HostServices, slot),
                ResolveOperands(operation),
                CrossedWords.Of(operation),
                _build.Target,
                chosen.Parameters,
                _build.Description.Set);

        if (taking) WriteHostCall(operation, position, site);
        else PutControlUnlessExecuting(position);

        if (operation.Result is null || returned is null) return;

        Put(operation, returned);
    }

    private void WriteNamedHostCall(MeaningOp operation, int position, string speaks)
    {
        var words = Words(operation);
        var taking = IsProtectedHostCall(operation);
        SaveStack(taking);
        if (taking) _build.Target.Protect();

        var returned = _build.Target.Call(FindHostCall(speaks, operation), words);
        if (taking) WriteHostCall(operation, position, null);

        if (operation.Result is null || returned is null) return;

        Put(operation, returned);
    }

    private ApiMethod FindHostCall(string speaks, MeaningOp operation)
    {
        if (_taken.TryGetValue(speaks, out var already)) return already;

        foreach (var hostCall in _build.Target.HostCalls)
            if (string.Equals(hostCall.Name, speaks, StringComparison.Ordinal))
                return _taken[speaks] = hostCall;

        List<MeaningType> passedTypes = [];
        foreach (var _ in operation.Operands) passedTypes.Add(WordMasks.Word);

        return _taken[speaks] = _build.Target.DeclareHostCall(
            speaks, operation.Result is null ? null : WordMasks.Word, passedTypes);
    }

    private bool Protects(MeaningOp operation)
    {
        return operation is { Effect: MeaningEffect.Cross, CanFault: true }
               && (operation.EnclosingRegion is not null || operation.Handler is not null)
               && _build.Description.Set.Needs(Requirement.Faults);
    }

    private bool IsProtectedHostCall(MeaningOp operation)
    {
        return Protects(operation)
               || (operation is { Effect: MeaningEffect.Cross, CanFault: true }
                   && _receivers.Count > 0
                   && _build.Description.Set.Needs(Requirement.Faults));
    }

    private bool IsTakenHostCall(MeaningOp operation)
    {
        return IsProtectedHostCall(operation)
               || (operation is { Effect: MeaningEffect.Cross, CanFault: true }
                   && (_build.Target.Isolates || operation.Filtering)
                   && _build.Description.Set.Needs(Requirement.Faults));
    }

    private void WriteHostCall(MeaningOp operation, int position, HostCallStart? site)
    {
        var target = _build.Target;
        MeaningValue? thrown = null;
        if (site is null)
        {
            var caught = target.Accept();
            RestoreStack();
            WriteEscape(caught);
        }
        else
        {
            // The filter restores the walking flag because the fault may go elsewhere.
            var walking = WalkingFlag();
            thrown = target.OpenFilter();
            var before = target.Read(walking);
            WriteEscape(thrown);
            CallSearch(ReceiversOf(operation), site);
            target.Write(walking, before);
            WriteEscape(target.CloseFilter(BranchCondition()));
            RestoreStack();
        }

        Searches(ReceiversOf(operation));
        target.Accepted();
        if (thrown is not null)
        {
            target.OpenClause();
            RestoreStack();
            WriteEscape(thrown);
            CleanupBody(ReceiversOf(operation));
            target.CloseClause();
        }

        PutControlUnlessExecuting(position);

        // A host call with a filter has nothing left to defer here because the search above finds the same row as the
        // filter.
        if (site is null) DefersCleanup(ReceiversOf(operation), false);

        WriteUnwind(ReceiversOf(operation), position);
    }

    private void PutControlUnlessExecuting(int position)
    {
        if (_executing is not null) return;

        PutsControlAt(position);
    }

    private void WriteSuspend(MeaningOp operation, int position)
    {
        var program = _writing
                      ?? throw new EmissionException(
                          "No program is being written and no activation of one stops anywhere.");

        var resumption = operation.Resumption
                         ?? throw new EmissionException(
                             "A suspension names the program a resumption of it enters and this names none.");

        if (resumption != program.Id)
            throw new EmissionException(
                $"A suspension stops program {program.Id} and names program {resumption} for its resumption but a "
                + "resumption enters the program that stopped.");

        List<MeaningValue> passed = [.. Words(operation)];
        var at = FakeFrameAt(operation, passed);
        var named = StoreAgain(program);

        List<MeaningValue> inputs = [];
        foreach (var parameter in program.Parameters)
            inputs.Add(Operand(parameter));

        List<MeaningValue> values = [];
        var holding = CountActivationValues(program);
        for (var value = 0; value < holding; value++)
            values.Add(RecordAt(value));

        StoreReentry(program, inputs, values, named);
        CrossedFakeFrameIn(operation, passed, at, named, position);
        PutControlUnlessExecuting(position);

        Put(operation, named);
    }

    private FakeInfo StoreEntry(MeaningOp operation, int enters)
    {
        if (!_programs.TryGetValue(enters, out var entered))
            throw new EmissionException($"A stand-in enters program {enters} that was not given to this drive.");

        if (entered.Arguments != 1)
            throw new EmissionException(
                $"A stand-in enters program {enters} with the machine as its one argument but that program takes "
                + $"{entered.Arguments}.");

        List<MeaningValue> passed = [.. Words(operation)];
        var at = FakeFrameAt(operation, passed);
        var named = entered.Machine is { } cells
            ? MachineRecordOf(entered, cells, passed[at])
            : StoreActivation(entered);

        List<MeaningValue> inputs = [passed[at]];
        while (inputs.Count < entered.Parameters.Count)
            inputs.Add(_build.Target.Constant(WordMasks.Word, 0));

        List<MeaningValue> values = [];
        var holding = entered.Suspends ? CountActivationValues(entered) : 0;
        for (var value = 0; value < holding; value++)
            values.Add(_build.Target.Constant(WordMasks.Word, 0));

        StoreReentry(entered, inputs, values, named);

        return new FakeInfo { Arguments = passed, At = at, Named = named };
    }

    private MeaningValue StoreAgain(MeaningProgram program)
    {
        var storedOn = _carriedOn
                        ?? throw new EmissionException(
                            "This build has no Suspension form and there is no store for activations.");

        var stoppedIn = _stoppedIn
                        ?? throw new EmissionException(
                            "This build has no Suspension form and no stop is stored.");

        var target = _build.Target;

        // A state machine keeps one record for its life because the framework resumes every activation through the
        // stand-in of its first stop.
        if (program.Machine is { } cells)
        {
            target.Write(storedOn, target.Constant(WordMasks.Word, 0));

            return MachineRecordOf(program, cells, Operand(program.Parameters[0]));
        }

        var fresh = target.Label();
        var held = target.Label();
        var carried = target.Read(storedOn);
        target.GoToWhen(WordMasks.AnyBitSet(target, carried), false, fresh);
        target.Write(stoppedIn, carried);
        target.Write(storedOn, target.Constant(WordMasks.Word, 0));
        target.GoTo(held);

        target.Mark(fresh);
        target.Write(stoppedIn, StoreActivation(program));

        target.Mark(held);

        return target.Read(stoppedIn);
    }

    private MeaningValue MachineRecordOf(MeaningProgram program, MachineCells cells, MeaningValue machine)
    {
        var stoppedIn = _stoppedIn
                        ?? throw new EmissionException(
                            "This build has no Suspension form and no stop is stored.");

        var target = _build.Target;
        var held = target.Label();
        var done = target.Label();
        var cell = WordMasks.Sum(target, machine, target.Constant(WordMasks.Word, cells.Record));
        var kept = ReadCell(cell);
        target.GoToWhen(WordMasks.AnyBitSet(target, kept), true, held);

        var taken = StoreActivation(program);
        target.Write(stoppedIn, taken);
        WriteCell(cell, taken);
        target.GoTo(done);

        target.Mark(held);
        target.Write(stoppedIn, kept);

        target.Mark(done);

        return target.Read(stoppedIn);
    }

    private MeaningValue StoreActivation(MeaningProgram entered)
    {
        var chosen = _build.Description.Of(Requirement.Suspension);
        var named = Serving<ISuspensionForm>(Requirement.Suspension).WriteSuspend(
            Family(Requirement.Suspension, Resumable, null),
            _build.Target.Constant(WordMasks.Word, NameOf(entered.Id)),
            _build.Target,
            chosen.Parameters);

        CheckOutstanding(named);

        return named;
    }

    private int FakeFrameAt(MeaningOp operation, IReadOnlyList<MeaningValue> passed)
    {
        var told = operation.HostCall
                   ?? throw new EmissionException(
                       "A stand-in reaches the host through a host call but this operation has none.");

        if (!_resolved.TryGetValue(told, out var member))
            throw new EmissionException(
                $"'{told}' matches no member of the module and the destination of a stand-in is unknown.");

        var at = HostCallee.ActivationArgument(member)
                 ?? throw new EmissionException(
                     $"'{told}' passes no state machine this module declares and none of its values is a stand-in for "
                     + "the activation.");

        return at < passed.Count
            ? at
            : throw new EmissionException(
                $"'{told}' has a stand-in at value {at} and this site passes {passed.Count} values.");
    }

    private MeaningValue? CrossedFakeFrameIn(
        MeaningOp operation, List<MeaningValue> passed, int at, MeaningValue named, int position)
    {
        var entry = _fakeFrame
                   ?? throw new EmissionException(
                       "This build has no Suspension form and no value can refer to a stand-in.");

        var chosen = _build.Description.Of(Requirement.Suspension);
        var form = Serving<ISuspensionForm>(Requirement.Suspension);
        var resumable = Family(Requirement.Suspension, Resumable, null);
        var standsIn = _build.Target.Call(
                           entry,
                           [
                               form.WriteResumedThrough(resumable, named, _build.Target, chosen.Parameters),
                               form.WriteCompletedThrough(resumable, named, _build.Target, chosen.Parameters)
                           ])
                       ?? throw new EmissionException(
                           "A stand-in is named by a value but the entry that resolves one returned none.");

        var slot = _build.Variant.SlotOf(position);
        var converters = Family(Requirement.Boundary, ConvertsValues, slot);
        passed[at] = _build.Target.Call(converters[HostValueRoutines.FromHost], [standsIn])
                       ?? throw new EmissionException(
                           "A stand-in is passed as a value but the folding returned none.");

        return Serving<IBoundaryForm>(Requirement.Boundary).WriteCross(
            converters,
            Family(Requirement.Boundary, HostServices, slot),
            new MeaningOp
            {
                Effect = MeaningEffect.Cross,
                Operands = passed,
                HostCall = operation.HostCall,
                CanFault = operation.CanFault
            },
            CrossedWords.Of(operation),
            _build.Target,
            _build.Description.Of(Requirement.Boundary).Parameters,
            _build.Description.Set);
    }

    private void CheckOutstanding(MeaningValue named)
    {
        var held = _build.Target.Label();
        _build.Target.GoToWhen(WordMasks.AnyBitSet(_build.Target, named), true, held);
        EngineRefusal.Raise(_build.Target, EngineRefusal.AllSuspensionsOutstanding);
        _build.Target.Mark(held);
    }

    private void StoreReentry(
        MeaningProgram entered,
        IReadOnlyList<MeaningValue> inputs,
        IReadOnlyList<MeaningValue> values,
        MeaningValue named)
    {
        var chosen = _build.Description.Of(Requirement.Suspension);
        var form = Serving<ISuspensionForm>(Requirement.Suspension);
        var resumable = Family(Requirement.Suspension, Resumable, null);
        var kept = form.CountValues(chosen.Parameters);
        var takes = Suspensions.WordsFor(inputs.Count + values.Count);
        if (takes > kept)
            throw new EmissionException(
                $"The Suspension form '{chosen.Form}' keeps {kept} values of one contained activation but a resumption "
                + $"of program {entered.Id} takes {takes}. Those are its {inputs.Count} inputs and {values.Count} "
                + "values beside the extent, how many inputs there are, the program it enters and the run it points "
                + "into.");

        var locations = Family(Requirement.Store, AddressableLocations, null);
        void Save(int word, MeaningValue value) =>
            form.WriteSave(resumable, locations, named, word, value, _build.Target, chosen.Parameters);

        var activation = _build.Description.Of(Requirement.Activation);
        var extent = Serving<IActivationForm>(Requirement.Activation).ExtentOf(entered, activation.Parameters);
        Save(Suspensions.ExtentWord, _build.Target.Constant(WordMasks.Word, extent));
        Save(Suspensions.InputsWord, _build.Target.Constant(WordMasks.Word, inputs.Count));
        Save(Suspensions.ProgramWord, _build.Target.Constant(WordMasks.Word, NameOf(entered.Id)));
        Save(Suspensions.PointedWord, _build.Target.Constant(WordMasks.Word, entered.AddressedPositions));

        for (var at = 0; at < inputs.Count; at++)
            Save(Suspensions.FirstInputWord + at, inputs[at]);

        for (var at = 0; at < values.Count; at++)
            Save(Suspensions.FirstInputWord + inputs.Count + at, values[at]);

        Suspensions.WriteKeep(
            resumable,
            locations,
            named,
            chosen.Parameters.Number(Suspensions.StatusAt),
            _build.Target.Constant(WordMasks.Word, Suspensions.Pending),
            _build.Target);

        RegisterStop(entered.Id, inputs.Count, values.Count);
    }

    private void RegisterStop(int program, int inputs, int values)
    {
        foreach (var (stopped, _, _) in _stopping)
            if (stopped == program)
                return;

        _stopping.Add((program, inputs, values));
    }

    private static int CountActivationValues(MeaningProgram program)
    {
        var values = 0;
        foreach (var value in program.Stored())
            if (value.Lifetime is LifetimeClass.Activation)
                values++;

        return values;
    }

    private void WriteAccept(MeaningOp operation, int position)
    {
        var program = _writing
                      ?? throw new EmissionException(
                          "No program is being written and no receiver of one is placed anywhere.");

        var chosen = _build.Description.Of(Requirement.Faults);
        var form = Serving<IFaultsForm>(Requirement.Faults);
        var reachable = Family(Requirement.Faults, FaultReachable, null);
        if (Receives(program, position))
        {
            Put(operation, form.WriteInFlight(reachable, _build.Target, chosen.Parameters));

            return;
        }

        var held = form.WriteLiveInFlight(reachable, _build.Target, chosen.Parameters);
        Put(
            operation,
            _handlerReceivers.ContainsKey((program.Id, position)) ? held : FromHost(position, held));
    }

    private MeaningValue ToHost(int position, MeaningValue word)
    {
        return _tells
            ? Boundaries.WriteOutbound(
                Family(Requirement.Boundary, ConvertsValues, _build.Variant.SlotOf(position)), _build.Target, word)
            : PassInput(position, HostValueRoutines.ToHost, word);
    }

    private MeaningValue FromHost(int position, MeaningValue number)
    {
        return _tells
            ? Boundaries.Unfolded(
                Family(Requirement.Boundary, ConvertsValues, _build.Variant.SlotOf(position)), _build.Target, number)
            : PassInput(position, HostValueRoutines.FromHost, number);
    }

    private MeaningValue PassInput(int position, int routine, MeaningValue word)
    {
        return _build.Target.Call(
                   Family(Requirement.Boundary, ConvertsValues, _build.Variant.SlotOf(position))[routine], [word])
               ?? throw new EmissionException(
                   "A value naming a thing the host contains is converted by a routine and this one returned none.");
    }

    private void WriteGuard(MeaningOp operation, int position)
    {
        if (operation.Control.Successors.Count == 0)
        {
            RaiseOperation(operation, position);

            return;
        }

        if (WriteRedirect(operation, position) is not { } bypassed)
        {
            Stays(position);

            return;
        }

        var raises = _build.Target.Label();
        _build.Target.GoToWhen(bypassed, false, raises);
        Stays(position);
        _build.Target.Mark(raises);
        RaiseOperation(operation, position);
    }

    private void RaiseOperation(MeaningOp operation, int position)
    {
        if (operation.Operands.Count is not (1 or 2))
            throw new EmissionException(
                "A raise names the fault it returns with in one operand and the object beside it in another but this "
                + $"one declares {operation.Operands.Count} operands.");

        var named = operation.Operands[0];
        if (named.Lifetime is not LifetimeClass.Constant)
        {
            WriteRaise(operation, position);

            return;
        }

        var chosen = _build.Description.Of(Requirement.Faults);
        Trace(EngineTrace.Raises, named.Bits);
        Serving<IFaultsForm>(Requirement.Faults).WriteRaise(
            Family(Requirement.Faults, FaultReachable, null),
            (int)named.Bits,
            operation.Operands.Count == 2
                ? FaultObjectOf(ToHost(position, WordOf(operation, 1)))
                : _build.Target.Constant(MeaningType.Reference, 0),
            _build.Target,
            chosen.Parameters);

        Searches(ReceiversOf(operation));
        DefersCleanup(ReceiversOf(operation), true);
        WriteUnwound(position, ReceiversOf(operation), (int)named.Bits, true);
    }

    private void WriteRaise(MeaningOp operation, int position)
    {
        if (!_build.Description.Set.Needs(Requirement.Faults))
            throw new EmissionException(
                "A raise reads the fault it returns with out of a location but this engine has no Faults. Nothing "
                + "contains one in flight.");

        var word = WordOf(operation, 0);
        Trace(EngineTrace.Raises, word);
        WriteEscape(FaultObjectOf(operation.LocatableArguments is [true] ? ToHost(position, word) : word));
        Searches(ReceiversOf(operation));
        DefersCleanup(ReceiversOf(operation), true);

        WriteUnwound(position, ReceiversOf(operation), null, true);
    }

    private void WriteEscape(MeaningValue fault)
    {
        var carried = _carried
                      ?? throw new EmissionException(
                          "This build has no Faults form and nothing turns a fault's name into a carrier.");

        var named = _build.Target.Call(_carrier ??= FaultCarrier.Declare(_build.Target), [fault])
                    ?? throw new EmissionException(
                        "The name of a fault whose object the host contains is a value and the entry returned none.");

        var carrier = _build.Target.Call(carried, [named])
                      ?? throw new EmissionException(
                          "A carrier is a value but the routine that produces one returned nothing.");

        Serving<IFaultsForm>(Requirement.Faults).WriteCrossed(
            Family(Requirement.Faults, FaultReachable, null),
            fault,
            carrier,
            _build.Target,
            _build.Description.Of(Requirement.Faults).Parameters);
    }

    private void WriteFaultStore()
    {
        if (!_build.Description.Set.Needs(Requirement.Faults)) return;

        var target = _build.Target;
        var chosen = _build.Description.Of(Requirement.Faults);
        var form = Serving<IFaultsForm>(Requirement.Faults);
        var chains = _build.Description.Set.Faults;
        var carried = target.DeclareRoutine(FaultStored, WordMasks.Word, [WordMasks.Word]);
        var named = target.Begin(carried)[0];
        for (var name = 0; name < chains.Count; name++)
        {
            if (chains.Thrown(name) is null || name == chains.Root) continue;

            var past = target.Label();
            target.GoToWhen(
                target.Compare(MeaningRelation.Equal, named, target.Constant(WordMasks.Word, name)), false, past);

            target.Return(target.Constant(WordMasks.Word, form.GetCarrier(name, chosen.Parameters)));
            target.Mark(past);
        }

        target.Return(target.Constant(WordMasks.Word, form.GetCarrier(chains.Root, chosen.Parameters)));
        target.End();
        _carried = carried;
    }

    private MeaningValue FaultObjectOf(MeaningValue word)
    {
        return _build.Target.Call(_object ??= FaultObject.Declare(_build.Target), [word])
               ?? throw new EmissionException(
                   "The thing a value names is returned by a host call and this one returned nothing.");
    }

    private void WriteEnter(MeaningOp operation)
    {
        var program = _writing
                      ?? throw new EmissionException(
                          "No program is being written and no region of one is entered.");

        if (operation.EnclosingRegion is { } region && program.Regions[region].Pending is not null) return;

        throw new EmissionException(
            "An entry declares that the activation requires the run of its region but this one is placed in no region "
            + "with a run.");
    }

    private void WriteLeave(MeaningOp operation, int position)
    {
        var program = _writing
                      ?? throw new EmissionException(
                          "No program is being written and there is no run to end.");

        if (operation.EnclosingRegion is not { } region)
            throw new EmissionException(
                "A leave ends the run a region's activation requires but this one is placed in no region.");

        if (program.Regions[region].Pending is null)
            throw new EmissionException(
                "A leave ends the run a region's activation requires but the region it is placed in requires none.");

        if (operation.Operands.Count != 1 + Enum.GetValues<FaultPart>().Length)
            throw new EmissionException(
                "A leave reads whether an unwinding entered the run it ends and each part of the fault the run holds "
                + $"but this one declares {operation.Operands.Count} operands.");

        if (!_build.Description.Set.Needs(Requirement.Faults)) return;

        var target = _build.Target;
        var chosen = _build.Description.Of(Requirement.Faults);
        var form = Serving<IFaultsForm>(Requirement.Faults);
        var reachable = Family(Requirement.Faults, FaultReachable, null);
        var away = target.Label();
        target.GoToWhen(WordOf(operation, 0), false, away);

        if (_found is { } found) target.Write(found, WordOf(operation, 1 + (int)FaultPart.Receiver));

        form.WriteCrossed(
            reachable,
            FaultObjectOf(WordOf(operation, 1 + (int)FaultPart.Object)),
            WordOf(operation, 1 + (int)FaultPart.Carrier),
            target,
            chosen.Parameters);

        WriteUnwound(position, ChainKey(program.Regions[region].Enclosing), null, false);
        target.Mark(away);
    }

    private void WriteHold(MeaningOp operation)
    {
        if (operation.Operands is not [_, { Lifetime: LifetimeClass.Constant } named])
            throw new EmissionException(
                "A hold reads whether an unwinding entered the run and names the part of the fault it keeps but this "
                + $"one declares {operation.Operands.Count} operands.");

        if (!_build.Description.Set.Needs(Requirement.Faults)) return;

        var target = _build.Target;
        var chosen = _build.Description.Of(Requirement.Faults);
        var form = Serving<IFaultsForm>(Requirement.Faults);
        var reachable = Family(Requirement.Faults, FaultReachable, null);
        var past = target.Label();

        // Reading a fault's object creates one if there is none. Nothing is read on an ordinary entry.
        target.GoToWhen(WordOf(operation, 0), false, past);
        Put(
            operation,
            (FaultPart)named.Bits switch
            {
                FaultPart.Carrier => form.WriteInFlight(reachable, target, chosen.Parameters),
                FaultPart.Object => form.WriteLiveInFlight(reachable, target, chosen.Parameters),
                _ => _found is { } found ? target.Read(found) : NextNumber(SearchNone)
            });

        target.Mark(past);
    }

    private void WriteUnwind(IReadOnlyList<CatchReceiver> chain, int position)
    {
        if (!_build.Description.Set.Needs(Requirement.Faults)) return;

        var chosen = _build.Description.Of(Requirement.Faults);
        var reachable = Family(Requirement.Faults, FaultReachable, null);
        var away = _build.Target.Label();
        var walking = Serving<IFaultsForm>(Requirement.Faults).WriteUnwinding(
            reachable, _build.Target, chosen.Parameters);

        Trace(EngineTrace.Unwinding, walking);
        _build.Target.GoToWhen(walking, false, away);

        WriteUnwound(position, chain, null, false);
        _build.Target.Mark(away);
    }

    private void WriteUnwound(int position, IReadOnlyList<CatchReceiver> chain, int? name, bool falls)
    {
        var target = _build.Target;
        var chosen = _build.Description.Of(Requirement.Faults);
        var form = Serving<IFaultsForm>(Requirement.Faults);
        var reachable = Family(Requirement.Faults, FaultReachable, null);
        MeaningValue? carrier = null;
        foreach (var receiver in chain)
        {
            if (receiver.PendingRun is { } owes)
            {
                form.WriteClear(reachable, owes, target, chosen.Parameters);
                Stays(position);

                return;
            }

            if (name is { } raised && receiver.Filter is null)
            {
                if (!form.Accepts(raised, receiver.Receiver, chosen.Parameters)) continue;

                form.WriteCarriesOn(reachable, receiver, target, chosen.Parameters);
                Stays(position);

                return;
            }

            var past = target.Label();
            if (Found(receiver) is { } found)
            {
                target.GoToWhen(found, false, past);
            }
            else
            {
                carrier ??= form.WriteInFlight(reachable, target, chosen.Parameters);
                target.GoToWhen(
                    form.WriteAccepts(reachable, receiver.Receiver, carrier, target, chosen.Parameters),
                    false,
                    past);
            }

            form.WriteCarriesOn(reachable, receiver, target, chosen.Parameters);
            target.Return(target.Constant(WordMasks.Word, PositionOf(position)));
            target.Mark(past);
        }

        if (_inFilter)
        {
            ClearVerdict();
        }
        else
        {
            form.WriteCarriesOn(reachable, null, target, chosen.Parameters);
        }

        if (falls) return;

        target.Return(target.Constant(WordMasks.Word, Ends()));
        target.Mark(target.Label());
    }

    private void Stays(int position)
    {
        _build.Target.Return(_build.Target.Constant(WordMasks.Word, PositionOf(position)));
        _build.Target.Mark(_build.Target.Label());
    }

    private IReadOnlyList<CatchReceiver> ReceiversOf(MeaningOp operation)
    {
        if (operation.EnclosingRegion is { } region) return ChainKey(region);
        if (operation.Handler is not { } handler) return [];

        var program = _writing
                      ?? throw new EmissionException(
                          "No program is being written and no receiver of one takes a fault.");

        return _handlerReceivers.TryGetValue((program.Id, handler), out var apart) ? [apart] : [];
    }

    private IReadOnlyList<CatchReceiver> ChainKey(int? region)
    {
        var program = _writing
                      ?? throw new EmissionException(
                          "No program is being written and no region of one encloses anything.");

        List<CatchReceiver> chain = [];
        if (region is not { } at) return chain;

        if (!_regionReceivers.TryGetValue((program.Id, at), out var innermost))
            throw new EmissionException(
                $"Region {at} of this program was named by nothing and a fault inside it reaches no receiver.");

        for (var held = innermost; held is not null; held = held.Enclosing) chain.Add(held);

        return chain;
    }

    private long Ends()
    {
        return Forms.Engine.Form.EndedAt(Forms.Engine.Parameters);
    }

    private static bool Receives(MeaningProgram program, int position)
    {
        foreach (var region in program.Regions)
            if (region.Receiver == position)
                return true;

        return false;
    }

    private void DriveProgram(MeaningOp operation)
    {
        if (operation.Result is not null)
        {
            var words = CodedWords(operation);
            if (words.Count != 1)
                throw new EmissionException(
                    $"A write to a named value stores its one operand there but this one declares {words.Count} "
                    + "operands.");
            if (Reached(operation.Result))
                throw new EmissionException(
                    "A write names a location the program reaches as the value it writes to but the drive writes only "
                    + "to a value it placed.");

            Put(operation, words[0]);

            return;
        }

        var written = Words(operation);
        if (written.Count != 2)
            throw new EmissionException(
                $"A write without a destination writes where an address points but this one declares {written.Count} "
                + "values.");

        WriteCell(written[0], written[1]);
    }

    private bool Reached(MeaningValue value)
    {
        return _writing is { } program && program.Reaches.Contains(value);
    }

    private void WriteCell(MeaningValue address, MeaningValue value)
    {
        StoreSite.Write(
            _build.Target,
            Family(Requirement.Store, AddressableLocations, null)[StoreRoutines.Write],
            _build.Target.Constant(WordMasks.Word, StoredClasses.Ordinal(LifetimeClass.Dynamic)),
            address,
            value);
    }

    private MeaningValue ReadCell(MeaningValue address)
    {
        return StoreSite.Read(
            _build.Target,
            Family(Requirement.Store, AddressableLocations, null)[StoreRoutines.Read],
            _build.Target.Constant(WordMasks.Word, StoredClasses.Ordinal(LifetimeClass.Dynamic)),
            address);
    }

    private IReadOnlyList<MeaningValue> Words(MeaningOp operation)
    {
        List<MeaningValue> words = [];
        for (var ordinal = 0; ordinal < operation.Operands.Count; ordinal++) words.Add(WordOf(operation, ordinal));

        return words;
    }

    private MeaningValue WordOf(MeaningOp operation, int ordinal)
    {
        return Handed(CodedWord(operation, ordinal));
    }

    private IReadOnlyList<MeaningValue> CodedWords(MeaningOp operation)
    {
        List<MeaningValue> words = [];
        for (var ordinal = 0; ordinal < operation.Operands.Count; ordinal++) words.Add(CodedWord(operation, ordinal));

        return words;
    }

    private MeaningValue CodedWord(MeaningOp operation, int ordinal)
    {
        if (_executing is not null) return RecordValue(ordinal);

        return _names
            ? Decoded(operation.Operands[ordinal], ReadFromPlacement(ordinal))
            : Operand(operation.Operands[ordinal]);
    }

    private MeaningValue ReadFromPlacement(int ordinal)
    {
        var finds = (_placements
                     ?? throw new EmissionException(
                         "No routine was declared for a placement and nothing finds the value one names."))
            .FindRoutine(_build.Variant.SlotOf(_at));

        var position = _build.Target.Constant(WordMasks.Word, PositionOf(_at));
        var named = _build.Target.Constant(WordMasks.Word, ordinal);
        var carried = _build.Target.Call(finds, [position, named])
                      ?? throw new EmissionException(
                          "A placement names a value and the routine finding one returned nothing.");

        return UncarryWord(carried, finds, position, named);
    }

    private MeaningOp ResolveOperands(MeaningOp operation)
    {
        return new MeaningOp
        {
            Effect = operation.Effect,
            Operands = Words(operation),
            Callee = operation.Callee,
            EnteredBy = operation.EnteredBy,
            Relation = operation.Relation,
            ConvertsTo = operation.ConvertsTo,
            ReadsSigned = operation.ReadsSigned,
            HostCall = operation.HostCall,
            LocatableArguments = operation.LocatableArguments,
            LocatableResult = operation.LocatableResult,
            CanFault = operation.CanFault
        };
    }

    private MeaningValue Operand(MeaningValue value)
    {
        if (value.Program is { } names)
            return _build.Target.Constant(WordMasks.Word, NameOf(names));

        if (value.Addressed is { } pointed)
            return ReadAddress(pointed);

        if (value.Pooled)
            return _pooled.TryGetValue(value.Bits, out var holds)
                ? CountActivationValues(LifetimeClass.Constant, holds)
                : throw new EmissionException(
                    "This value names a string of this build's own but the engine writes none. No location contains "
                    + "what the host made of it.");

        if (LockedKeyAt(value) is { } sealedAt)
            return CountActivationValues(LifetimeClass.Constant, sealedAt);

        if (value.Lifetime is LifetimeClass.Constant)
            return SplitConstant(value)
                   ?? _build.Target.StatedConstant(WordMasks.Word, value.Bits, IsNumber(value));

        return Decoded(value, Stored(value));
    }

    private MeaningValue Stored(MeaningValue value)
    {
        if (Peek(value) is { } peeked) return peeked;

        if (!_valuePlacements.TryGetValue(value, out var placement))
            throw new EmissionException(
                $"Value {value.Id} was never placed and nothing reads the value holding it.");

        if (value.Lifetime is LifetimeClass.Activation) return ValueInRecord(placement);

        return Serving<IStoreForm>(Requirement.Store).WriteRead(
            Family(Requirement.Store, AddressableLocations, null)[StoreRoutines.Read],
            placement,
            _build.Target,
            _build.Description.Of(Requirement.Store).Parameters);
    }

    private MeaningValue ValueInRecord(ValuePlacement placement)
    {
        var chosen = _build.Description.Of(Requirement.Activation);

        return Serving<IActivationForm>(Requirement.Activation).WriteLive(
            Family(Requirement.Activation, ActivationValues, null)[ActivationValueRoutines.Read],
            Family(Requirement.Store, AddressableLocations, null),
            PlanPositions(placement),
            SiteKey(),
            _build.Target,
            chosen.Parameters);
    }

    private MeaningValue ReadAddress(int at)
    {
        var chosen = _build.Description.Of(Requirement.Activation);

        return Serving<IActivationForm>(Requirement.Activation).WriteAddressed(
            Family(Requirement.Activation, ActivationValues, null)[ActivationValueRoutines.Address],
            at,
            _build.Target,
            chosen.Parameters);
    }

    private MeaningValue RecordAt(int position)
    {
        var chosen = _build.Description.Of(Requirement.Activation);

        return Serving<IActivationForm>(Requirement.Activation).WriteLive(
            Family(Requirement.Activation, ActivationValues, null)[ActivationValueRoutines.Read],
            Family(Requirement.Store, AddressableLocations, null),
            position,
            SiteKey(),
            _build.Target,
            chosen.Parameters);
    }

    private void StoreAt(int position, MeaningValue word)
    {
        var chosen = _build.Description.Of(Requirement.Activation);
        Serving<IActivationForm>(Requirement.Activation).WriteHolds(
            Family(Requirement.Activation, ActivationValues, null)[ActivationValueRoutines.Write],
            Family(Requirement.Store, AddressableLocations, null),
            position,
            SiteKey(),
            word,
            _build.Target,
            chosen.Parameters);
    }

    private void StorePlacement(ValuePlacement placement, MeaningValue word)
    {
        var chosen = _build.Description.Of(Requirement.Activation);
        Serving<IActivationForm>(Requirement.Activation).WriteHolds(
            Family(Requirement.Activation, ActivationValues, null)[ActivationValueRoutines.Write],
            Family(Requirement.Store, AddressableLocations, null),
            PlanPositions(placement),
            SiteKey(),
            word,
            _build.Target,
            chosen.Parameters);
    }

    private long SiteKey()
    {
        return _writing is null ? 0 : ((long)_writing.Id << 32) ^ (uint)_at;
    }

    private static int PlanPositions(ValuePlacement placement)
    {
        var at = placement.Word();

        return at <= int.MaxValue
            ? (int)at
            : throw new EmissionException(
                $"{placement} is placed at a position no record of an activation counts to.");
    }

    private void Put(MeaningOp operation, MeaningValue word)
    {
        if (operation.Result is not { } defined) return;

        if (_executing is not null)
        {
            RecordPut(operation, word);

            return;
        }

        word = Encoded(defined, word);
        if (!_names)
        {
            Assign(defined, word);

            return;
        }

        var holds = (_placements
                     ?? throw new EmissionException(
                         "No routine was declared for a placement and nothing writes to the location one names."))
            .StoreRoutine(_build.Variant.SlotOf(_at));

        var position = _build.Target.Constant(WordMasks.Word, PositionOf(_at));
        _build.Target.Call(holds, [position, WriteFaultStore(word, holds, position)]);
    }

    private void Assign(MeaningValue value, MeaningValue word)
    {
        if (Push(value, word)) return;

        if (value.Lifetime is LifetimeClass.Constant)
            throw new EmissionException($"Value {value.Id} is constant and nothing writes it.");

        if (!_valuePlacements.TryGetValue(value, out var placement))
            throw new EmissionException(
                $"Value {value.Id} was never placed and there is no location to write to.");

        if (value.Lifetime is LifetimeClass.Activation)
        {
            StorePlacement(placement, word);

            return;
        }

        Serving<IStoreForm>(Requirement.Store).WriteWrite(
            Family(Requirement.Store, AddressableLocations, null)[StoreRoutines.Write],
            word,
            placement,
            _build.Target,
            _build.Description.Of(Requirement.Store).Parameters);
    }

    private MeaningValue CountActivationValues(LifetimeClass lifetime, long position)
    {
        return StoreSite.Read(
            _build.Target,
            Family(Requirement.Store, AddressableLocations, null)[StoreRoutines.Read],
            _build.Target.Constant(WordMasks.Word, StoredClasses.Ordinal(lifetime)),
            _build.Target.Constant(WordMasks.Word, position));
    }

    private MeaningValue Widen(MeaningValue value)
    {
        return WordMasks.Word.Accepts(value.Type)
            ? value
            : _build.Target.Compute(MeaningEffect.Convert, WordMasks.Word, [value]);
    }

    private sealed class FakeInfo
    {
        public required List<MeaningValue> Arguments { get; init; }

        public required int At { get; init; }

        public required MeaningValue Named { get; init; }
    }
}
