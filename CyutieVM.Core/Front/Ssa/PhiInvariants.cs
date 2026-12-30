using CyutieVM.Core.Front.ControlFlow;

namespace CyutieVM.Core.Front.Ssa;

internal static class PhiInvariants
{
    public static void Check(IReadOnlyList<SsaPhi> phis, IReadOnlySet<SsaVariable> inMemory)
    {
        foreach (var phi in phis)
        {
            if (inMemory.Contains(phi.Variable))
                throw Broken(phi, "its variable lives in memory and no phi may merge it");

            if (!ReferenceEquals(phi.Result.DefBlock, phi.Header) || !phi.Result.IsPhi)
                throw Broken(phi, "its result is not a phi value defined at its header");

            HashSet<Block> named = new(ReferenceEqualityComparer.Instance);
            foreach (var (pred, _) in phi.Sources)
                if (!named.Add(pred))
                    throw Broken(phi, $"it names predecessor {pred} twice");

            var expected = new HashSet<Block>(phi.Header.Predecessors, ReferenceEqualityComparer.Instance);
            if (!named.SetEquals(expected))
                throw Broken(phi, $"it names {named.Count} predecessors and its header has {expected.Count}");
        }
    }

    private static InvalidOperationException Broken(SsaPhi phi, string reason)
    {
        return new InvalidOperationException($"The phi {phi.Result} at {phi.Header} is malformed: {reason}.");
    }
}
