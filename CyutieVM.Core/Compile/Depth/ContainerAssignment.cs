using CyutieVM.Core.Protection.Encoding;

namespace CyutieVM.Core.Compile.Depth;

/// <summary>Represents which body reads each container of a build and the run of slots it uses.</summary>
internal sealed class ContainerAssignment
{
    /// <summary>The deepest a stack can go before one member has to read two containers.</summary>
    internal const int DeepestServed = 2;

    private ContainerAssignment(Reading guest, Reading interpreters, Reading stacked, bool deep)
    {
        Guest = guest;
        Interpreters = interpreters;
        Inner = stacked;
        HostEntry = deep ? stacked : guest;
    }

    /// <summary>Gets the reading of the user's own program.</summary>
    internal Reading Guest { get; }

    /// <summary>Gets the reading of the containers a level's variant runs.</summary>
    internal Reading Interpreters { get; }

    /// <summary>Gets the reading of the container a level below the outermost runs.</summary>
    internal Reading Inner { get; }

    internal Reading HostEntry { get; }

    internal static ContainerAssignment For(
        int variant, int deepest, bool weaving, bool resolving = true, int levelBodies = 1)
    {
        if (deepest > DeepestServed)
            throw new NotSupportedException(
                $"This build reaches level {deepest} but a stacked member works only up to level {DeepestServed}. From "
                + $"level {DeepestServed + 1} it would read one container under two runs.");

        if (!resolving)
            return new ContainerAssignment(
                Reading.Canonical, Reading.Canonical, Reading.Canonical, false);

        var shapes = variant < 1 ? 1 : variant;

        // An interleaved program keeps its spread across the shapes of its variant even when a level reads it too.
        // Others spread across the bodies of the level.
        var bodies = weaving ? shapes : levelBodies < 1 ? 1 : levelBodies;

        // The program must take the first run because a variant's shapes are stored in an array indexed from zero.
        var guest = weaving ? Reading.ForVariant(bodies) : Reading.ForLevel(0, bodies);

        return deepest < 1
            ? new ContainerAssignment(guest, Reading.Canonical, Reading.Canonical, false)
            : new ContainerAssignment(
                guest,
                Reading.OnAVariant(bodies, shapes),
                deepest > 1 ? Reading.ForLevel(bodies + shapes, 1) : Reading.Canonical,
                deepest > 1);
    }
}
