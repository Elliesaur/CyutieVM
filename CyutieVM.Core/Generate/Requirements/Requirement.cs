namespace CyutieVM.Core.Generate.Requirements;

internal enum Requirement
{
    /// <summary>Derives every chosen value from one seed that both sides recover exactly.</summary>
    Seed,

    /// <summary>Keeps every value reachable for its whole lifetime and no longer.</summary>
    ExtentAndLifetime,

    /// <summary>Reads back what was written to a location and aliases only where the program says so.</summary>
    Store,

    /// <summary>Stores something other than the intended value and never stores the inverse.</summary>
    Masking,

    /// <summary>Recovers the operations the compiler meant from a closed set of effects.</summary>
    Program,

    /// <summary>Identifies the next operation and redirects it where the compiler directs.</summary>
    Control,

    /// <summary>Invokes a part of the program and returns from it within a checked bound.</summary>
    Activation,

    /// <summary>Returns with a fault and walks the nesting for a receiver that accepts it.</summary>
    Faults,

    /// <summary>Stops an activation and enters its program again later with the same inputs.</summary>
    Suspension,

    /// <summary>Passes values to the host and back and keeps the host's semantics.</summary>
    Boundary,

    /// <summary>Decides the distinctions the source language requires with nothing that names them.</summary>
    Identity,

    Readiness,

    /// <summary>Returns, faults or diverges only where the source diverges.</summary>
    Progress,

    /// <summary>Gives every entry its own activation where two may run at once.</summary>
    Isolation
}
