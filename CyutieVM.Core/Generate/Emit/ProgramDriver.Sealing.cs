using CyutieVM.Core.Generate.Emit.Keys;
using CyutieVM.Core.Generate.Forms.Routines;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Providers.Boundary;
using CyutieVM.Core.Generate.Providers.Readiness;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Emit;

// The sealing half of `ProgramDriver`. Sealed numbers are written where the program reads them only after a candidate
// has been bound.
internal sealed partial class ProgramDriver
{
    private const string UnlocksRoutine = "programUnseals";

    private readonly LockedPrograms _locked;
    private readonly Dictionary<(int Program, long Number), long> _lockedAt = [];
    private ApiMethod? _unlocks;

    private void WriteLocking()
    {
        var parts = StagedKeyBytes.Of(_locked, [.. _programs.Values], _executes, _texts);
        if (parts.Count == 0) return;

        var next = Constants() - 1 - TextLocations;
        List<(LifetimeClass Class, long Position)> held = [];
        foreach (var part in parts)
        {
            foreach (var number in part.Numbers)
            {
                _lockedAt[(part.Program, number)] = next;
                held.Add((LifetimeClass.Constant, next--));
            }

            held.AddRange(part.Cells.Select(cell => (LifetimeClass.Dynamic, cell.Position)));
        }

        var target = _build.Target;
        var unseals = StagedKeyBytes.DeclareUnlocks(target);
        var reads = StagedKeyBytes.DeclareReader(target);
        var puts = Family(Requirement.Store, AddressableLocations, null)[StoreRoutines.Write];
        var routine = target.DeclareRoutine(UnlocksRoutine, null, []);

        target.Begin(routine);
        var unready = target.Label();
        var staged = target.Call(unseals, [])
                     ?? throw new EmissionException("Staging the sealed parts returns a value and it returned none.");

        target.GoToWhen(WordMasks.AnyBitSet(target, staged), false, unready);
        for (var number = 0; number < held.Count; number++)
            WriteStore(
                puts,
                held[number].Class,
                held[number].Position,
                target.Call(reads, [NextNumber((long)number * Stagings.WordBytes)])
                ?? throw new EmissionException("Reading a staged number returns the number and it returned none."));

        foreach (var text in _texts.LockedTexts) _texts.WriteOpening(target, text, TextAt(text));

        target.Mark(unready);
        target.Return(null);
        target.End();
        _unlocks = routine;
    }

    private long? LockedKeyAt(MeaningValue value)
    {
        if (_writing is not { } program || !MeaningProgram.IsNumber(value)) return null;

        return _lockedAt.TryGetValue((program.Id, value.Bits), out var at) ? at : null;
    }

    private void WriteUnlock(MeaningOp operation)
    {
        if (_unlocks is null || operation.Effect is not MeaningEffect.Cross) return;
        if (operation.HostCall is not (Boundaries.BindsRegion or Boundaries.BindsRegionFromText)) return;

        _build.Target.Call(_unlocks, []);
    }
}
