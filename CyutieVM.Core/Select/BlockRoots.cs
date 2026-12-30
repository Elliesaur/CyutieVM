using CyutieVM.Core.EGraph;
using CyutieVM.Core.Front.Ssa;
using CyutieVM.Core.Select.Lowering;

namespace CyutieVM.Core.Select;

internal static class BlockRoots
{
    public static IReadOnlyList<EClassId> ForExtraction(BlockCode code)
    {
        List<EClassId> roots = [code.Effect];
        foreach (var output in code.Outputs.Values) roots.Add(output);
        if (code.ReturnValue is { } returned) roots.Add(returned);
        if (code.RaiseValue is { } raised) roots.Add(raised);
        if (code.RaiseMaskValue is { } raisedMask) roots.Add(raisedMask);
        if (code.SwitchIndex is { } switched) roots.Add(switched);
        if (code.TailTransfer is { } transfer)
            foreach (var argument in transfer.Arguments)
                roots.Add(argument);

        if (code.CompareBranch is { } compareBranch) roots.Add(compareBranch.Compare);

        return roots;
    }

    /// <summary>Returns the values a block defines for other blocks in definition order.</summary>
    public static IReadOnlyList<(SsaValue Value, EClassId Class)> Homed(BlockCode code)
    {
        List<(SsaValue Value, EClassId Class)> homed = [];
        foreach (var (value, output) in code.Outputs) homed.Add((value, output));
        homed.Sort((left, right) => left.Value.Id.CompareTo(right.Value.Id));

        return homed;
    }
}
