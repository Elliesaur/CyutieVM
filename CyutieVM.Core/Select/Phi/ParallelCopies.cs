namespace CyutieVM.Core.Select.Phi;

/// <summary>Orders the copies of one edge into steps that run one at a time.</summary>
internal static class ParallelCopies
{
    public static void Emit<TLoc>(IReadOnlyList<(TLoc Dst, TLoc Src)> copies, ICopySink<TLoc> sink)
        where TLoc : notnull
    {
        Dictionary<TLoc, TLoc> destinations = [];
        foreach (var (destination, source) in copies)
        {
            if (destinations.TryGetValue(destination, out var already))
                throw sink.Refusal(
                    $"Two live values share the location {destination} and are copied from {already} and {source}. One "
                    + "parallel copy step would write it twice.");

            destinations[destination] = source;
        }

        foreach (var step in PhiResolver.SequenceParallelCopies(copies))
            switch (step.Kind)
            {
                case ParallelCopyStepKind.Move:
                    sink.Copy(step.Dst, step.Src);
                    break;
                case ParallelCopyStepKind.MoveToTemp:
                    sink.Copy(sink.Temp(step.TempSlot, step.Src), step.Src);
                    break;
                case ParallelCopyStepKind.MoveFromTemp:
                    sink.Copy(step.Dst, sink.Temp(step.TempSlot, step.Dst));
                    break;
                default:
                    throw sink.Refusal($"A phi copy step of kind {step.Kind} is not one a sink writes.");
            }
    }

    public static int TempsNeeded<TLoc>(IReadOnlyList<(TLoc Dst, TLoc Src)> copies)
        where TLoc : notnull
    {
        var temps = 0;
        foreach (var step in PhiResolver.SequenceParallelCopies(copies))
            if (step.Kind is ParallelCopyStepKind.MoveToTemp)
                temps = Math.Max(temps, step.TempSlot + 1);

        return temps;
    }
}
