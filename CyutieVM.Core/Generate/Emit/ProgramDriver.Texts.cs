using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Forms.Routines;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Providers.Boundary;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Emit;

// The half of `ProgramDriver` that writes the texts of the programs. They are stored sealed and a program opens its own
// where it begins.
internal sealed partial class ProgramDriver
{
    private readonly Dictionary<int, ApiMethod> _opensTexts = [];
    private readonly Dictionary<int, long> _textsOpened = [];
    private readonly SealedTexts _texts;

    /// <summary>Gets how many locations of the constant class the texts take from the end.</summary>
    private int TextLocations => _literals.Count + _texts.Users.Count;

    private void WriteStringsRoutine()
    {
        if (_literals.Count == 0 && _runs.Count == 0) return;

        var target = _build.Target;
        var laying = target.DeclareRoutine(StringsRoutine, null, []);
        try
        {
            _texts.WriteRoutines(
                target,
                Family(Requirement.Store, AddressableLocations, null),
                (letters, count, key) => MakeText(Boundaries.OpensText, letters, count, key),
                (letters, count) => MakeText(Boundaries.TextOut, letters, count));

            var related = Related();
            var locked = _texts.LockedTexts.ToHashSet();
            target.Begin(laying);
            for (var text = 0; text < _literals.Count; text++)
            {
                _pooled[_literals[text].Reference] = TextAt(text);
                if (locked.Contains(text)) continue;

                related.PutRun(
                    target, LifetimeClass.Dynamic, _literals[text].Run, [_literals[text].Text.Length]);
                if (_literals[text].Text.Length > 0)
                    related.PutRun(
                        target, LifetimeClass.Dynamic, _literals[text].Characters, _texts.Sealed(text));
            }

            // No string is made yet.
            if (TextLocations > 0)
                related.PutRun(
                    target, LifetimeClass.Constant, Constants() - TextLocations, new long[TextLocations]);

            foreach (var run in _runs.Where(run => !_texts.IsLocked(run)))
                related.PutRun(target, LifetimeClass.Dynamic, run.Position, run.Cells);

            _texts.WriteLettersOpening(target);
            target.Return(null);
            target.End();
            WriteTextRoutines();
        }
        catch (Exception refused) when (refused is EmissionException or FormCompositionException
                                           or InvalidOperationException or NotSupportedException
                                           or KeyNotFoundException or ArgumentException)
        {
            target.Withdraw(laying);
            _pooled.Clear();
            _tally.Declined(
                $"the {_literals.Count} strings and {_runs.Count} runs of cells this build's programs name are "
                + $"written by nothing: {refused.Message}");

            return;
        }

        _fillers.Add(laying);
        _tally.Pooled(_literals.Count);
    }

    // Each program has a routine that opens its texts and a location that says that it ran.
    private void WriteTextRoutines()
    {
        var target = _build.Target;
        var writes = Family(Requirement.Store, AddressableLocations, null)[StoreRoutines.Write];
        foreach (var (program, used) in _texts.Users)
        {
            var opened = Constants() - 1 - _literals.Count - _opensTexts.Count;
            var opens = target.DeclareRoutine($"programTexts{program}", null, []);
            target.Begin(opens);
            foreach (var text in used) _texts.WriteOpening(target, text, TextAt(text));

            WriteStore(writes, LifetimeClass.Constant, opened, NextNumber(1));
            target.Return(null);
            target.End();
            _opensTexts[program] = opens;
            _textsOpened[program] = opened;
        }
    }

    private void OpenTexts(MeaningProgram program)
    {
        if (!_opensTexts.TryGetValue(program.Id, out var opens)) return;

        var target = _build.Target;
        var past = target.Label();
        var opened = CountActivationValues(LifetimeClass.Constant, _textsOpened[program.Id]);
        target.GoToWhen(WordMasks.AnyBitSet(target, opened), true, past);
        target.Call(opens, []);
        target.Mark(past);
    }

    private long TextAt(int text)
    {
        return Constants() - 1 - text;
    }

    private MeaningValue MakeText(string service, params MeaningValue[] words)
    {
        var chosen = _build.Description.Of(Requirement.Boundary);
        var slot = _build.Variant.SlotOf(0);
        var hostCall = new MeaningOp
        {
            Effect = MeaningEffect.Cross,
            HostCall = service,
            Operands = words,
            Result = _build.Target.Constant(MeaningType.Reference, 0)
        };

        return Serving<IBoundaryForm>(Requirement.Boundary).WriteCross(
                   Family(Requirement.Boundary, ConvertsValues, slot),
                   Family(Requirement.Boundary, HostServices, slot),
                   hostCall,
                   CrossedWords.Of(hostCall),
                   _build.Target,
                   chosen.Parameters,
                   _build.Description.Set)
               ?? throw new EmissionException(
                   "Making a string the host contains returns the value naming it and this host call returned "
                   + "none.");
    }
}
