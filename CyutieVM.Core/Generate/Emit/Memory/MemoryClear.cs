using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Providers.Activation;
using CyutieVM.Core.Generate.Providers.Store;
using CyutieVM.Core.Generate.Providers.Suspension;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Emit.Memory;

internal static class MemoryClear
{
    private const string ProgressName = "memoryLaidTo";

    public static ApiState Declare(IEngineTarget target)
    {
        return target.DeclareState(ProgressName, WordMasks.Word);
    }

    /// <summary>
    /// Returns the runs of the dynamic class that are read before written. They are ascending and disjoint.
    /// </summary>
    public static IReadOnlyList<(long From, long To)> Runs(FormDescription description, long bound)
    {
        return Merged(description, bound, false);
    }

    public static IReadOnlyList<(long From, long To)> RunsToClear(
        FormDescription description, long bound, HeapRange? collected)
    {
        var runs = Merged(description, bound, true);
        if (collected is null) return runs;

        List<(long From, long To)> cut = [];
        foreach (var (from, to) in runs)
        {
            if (from < collected.Cursor) cut.Add((from, Math.Min(to, collected.Cursor)));
            if (to > collected.Limit) cut.Add((Math.Max(from, collected.Limit), to));
        }

        return cut;
    }

    /// <summary>Writes code that clears the runs the first time control arrives.</summary>
    public static void Write(
        IEngineTarget target, ApiState laidTo, ApiMethod writes, IReadOnlyList<(long From, long To)> runs)
    {
        if (runs.Count < 1 || runs[^1].To < 1)
            throw new EmissionException(
                "The chosen Store form has no location of the dynamic class and a program has no place to keep what "
                + "outlives the activation writing it.");

        var dynamic = target.Constant(WordMasks.Word, StoredClasses.Ordinal(LifetimeClass.Dynamic));
        var nothing = target.Constant(WordMasks.Word, 0);
        var laid = target.Label();
        target.GoToWhen(target.Read(laidTo), true, laid);

        foreach (var (from, to) in runs)
        {
            target.Write(laidTo, target.Constant(WordMasks.Word, from));
            var next = target.Label();
            target.Mark(next);
            var at = target.Read(laidTo);
            StoreSite.Write(target, writes, dynamic, at, nothing);
            var moved = target.Compute(MeaningEffect.Add, WordMasks.Word, [at, target.Constant(WordMasks.Word, 1)]);
            target.Write(laidTo, moved);
            target.GoToWhen(
                target.Compare(MeaningRelation.Less, moved, target.Constant(WordMasks.Word, to)),
                true,
                next);
        }

        target.Mark(laid);
    }

    private static IReadOnlyList<(long From, long To)> Merged(FormDescription description, long bound, bool opening)
    {
        var whole = new List<(long From, long To)> { (0, bound) };
        if (!description.Set.Needs(Requirement.ExtentAndLifetime)) return whole;

        var chosen = description.Of(Requirement.ExtentAndLifetime);
        if (FormCatalog.ProviderOf(chosen) is not IExtentAndLifetimeForm) return whole;

        List<(long From, long To)> runs = [(0, Math.Min(description.Set.Needed.MemoryPositions, bound))];
        var banded = false;
        foreach (var (requirement, form) in description.Forms)
        {
            if (ClaimedRun.Of(form.Parameters) is not { Lifetime: LifetimeClass.Dynamic } claimed) continue;
            if (requirement == Requirement.Activation)
            {
                banded |= form.Form == ExplicitFrameBandProvider.Name;

                continue;
            }

            if (opening && requirement == Requirement.Suspension
                && form.Form is StateInCellsProvider.Name or FreeListStateProvider.Name)
                continue;

            runs.Add((claimed.From, Math.Min(claimed.From + claimed.Locations, bound)));
        }

        List<(long From, long To)> merged = [];
        foreach (var (from, to) in runs.Where(run => run.To > run.From).OrderBy(run => run.From))
        {
            if (merged.Count > 0 && from <= merged[^1].To)
                merged[^1] = (merged[^1].From, Math.Max(merged[^1].To, to));
            else
                merged.Add((from, to));
        }

        if (merged.Count > 0) return merged;

        return banded ? [(0, Math.Min(1, bound))] : whole;
    }
}
