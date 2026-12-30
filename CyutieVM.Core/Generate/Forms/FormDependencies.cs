using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Forms;

internal static class FormDependencies
{
    static FormDependencies()
    {
        Requirement[] order =
        [
            Requirement.Seed,
            Requirement.ExtentAndLifetime,
            Requirement.Masking,
            Requirement.Store,
            Requirement.Program,
            Requirement.Control,
            Requirement.Activation,
            Requirement.Faults,
            Requirement.Suspension,
            Requirement.Boundary,
            Requirement.Identity,
            Requirement.Readiness,

            // Keep Isolation last. Its two values come after all others and leave the other choices unchanged.
            Requirement.Isolation
        ];

        Dictionary<Requirement, IReadOnlyList<Requirement>> mayBuildOn = new()
        {
            [Requirement.Seed] = [],
            [Requirement.ExtentAndLifetime] = [],
            [Requirement.Masking] = [Requirement.Seed],
            [Requirement.Store] = [Requirement.ExtentAndLifetime, Requirement.Seed, Requirement.Masking],
            [Requirement.Program] = [Requirement.Store, Requirement.ExtentAndLifetime, Requirement.Seed],
            [Requirement.Control] = [Requirement.Program, Requirement.Store, Requirement.Seed],
            [Requirement.Activation] = [Requirement.Store, Requirement.ExtentAndLifetime, Requirement.Control],
            [Requirement.Faults] = [Requirement.Activation, Requirement.Store, Requirement.Program],
            [Requirement.Suspension] = [Requirement.Activation, Requirement.Store, Requirement.ExtentAndLifetime],
            [Requirement.Boundary] = [Requirement.Store, Requirement.Activation],
            [Requirement.Identity] = [Requirement.Store, Requirement.ExtentAndLifetime, Requirement.Boundary],
            [Requirement.Readiness] = [Requirement.Seed, Requirement.Program, Requirement.Store],

            [Requirement.Isolation] = [Requirement.ExtentAndLifetime, Requirement.Store, Requirement.Activation]
        };

        Assert(order, mayBuildOn);

        Order = order;
        MayBuildOn = mayBuildOn;
    }

    /// <summary>Gets the choice order. Each requirement comes after everything it may build on.</summary>
    public static IReadOnlyList<Requirement> Order { get; }

    public static IReadOnlyDictionary<Requirement, IReadOnlyList<Requirement>> MayBuildOn { get; }

    public static bool Permits(Requirement requirement, Requirement beneath)
    {
        return MayBuildOn.TryGetValue(requirement, out var named) && named.Contains(beneath);
    }

    private static void Assert(
        IReadOnlyList<Requirement> order,
        IReadOnlyDictionary<Requirement, IReadOnlyList<Requirement>> mayBuildOn)
    {
        Dictionary<Requirement, int> at = new();
        for (var position = 0; position < order.Count; position++)
            if (!at.TryAdd(order[position], position))
                throw new InvalidOperationException(
                    $"The draw order lists {order[position]} twice.");

        foreach (var requirement in Enum.GetValues<Requirement>())
        {
            if (requirement is Requirement.Progress)
            {
                if (at.ContainsKey(requirement) || mayBuildOn.ContainsKey(requirement))
                    throw new InvalidOperationException(
                        "Neither the draw order nor the dependency graph can contain Progress because no form "
                        + "implements it.");

                continue;
            }

            if (!at.ContainsKey(requirement))
                throw new InvalidOperationException(
                    $"The draw order has no position for {requirement}. Every requirement needs one to get a form.");
        }

        foreach (var (requirement, beneath) in mayBuildOn)
        {
            if (!at.TryGetValue(requirement, out var position))
                throw new InvalidOperationException(
                    $"The dependency graph has a row for {requirement} but the draw order does not contain it.");

            foreach (var named in beneath)
            {
                if (named == requirement)
                    throw new InvalidOperationException(
                        $"{requirement} may build on itself. No order can place it after what it reads.");

                if (!at.TryGetValue(named, out var earlier))
                    throw new InvalidOperationException(
                        $"{requirement} may build on {named} but the draw order does not contain that.");

                if (earlier > position)
                    throw new InvalidOperationException(
                        $"{requirement} may build on {named} but the draw order places that later. The order is not a "
                        + "topological order of the graph.");
            }
        }

        foreach (var requirement in order)
            if (!mayBuildOn.ContainsKey(requirement))
                throw new InvalidOperationException(
                    $"The dependency graph has no row for {requirement}. Nothing limits what its form may request.");
    }
}
