using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Providers.Program;

internal static class RecoveredOperations
{
    public const string RecoversOperations = "recovers-operations";

    public const string AddressableLocations = "addressable-locations";

    /// <summary>The number of routines when the engine passes an operation and the places of its values.</summary>
    public const int PlacedFamilySize = 6;

    /// <summary>
    /// Positions in that family of the shape value, the class of an ordinal, an operand and the result.
    /// </summary>
    public const int ShapeAt = 2;

    public const int ShapeClassAt = 3;

    public const int OperandAt = 4;

    public const int ResultAt = 5;

    /// <summary>The fixed class meaning that the number beside it is the value itself. No Store form uses it.</summary>
    public const long ImmediateClass = 4;

    /// <summary>The fixed class of no location. An operation that defines no value returns it.</summary>
    public const long NoClass = 5;

    /// <summary>
    /// The fixed class meaning that the number beside it is a position the running activation points into.
    /// </summary>
    public const long AddressableClass = 6;

    public static IReadOnlySet<MeaningEffect> Every { get; } = new HashSet<MeaningEffect>(
        Enum.GetValues<MeaningEffect>());

    public static IReadOnlyList<ApiMethod> Locations(EngineBuild build)
    {
        var family = build.ApiOf(Requirement.Store).EntriesFor(AddressableLocations);

        return family.Count == 2
            ? family
            : throw new EmissionException(
                $"'{AddressableLocations}' declares a read and a write but this one declares {family.Count} routines.");
    }

    /// <summary>Determines whether an operation ends the walk over its activation.</summary>
    public static bool LeavesWalk(MeaningOp operation)
    {
        return operation.Effect is MeaningEffect.Return or MeaningEffect.Raise or MeaningEffect.Invoke
               || (operation.Effect == MeaningEffect.Leave && operation.Control.Successors.Count == 0);
    }

    /// <summary>Determines whether the walk over the activation ends in one block.</summary>
    public static bool Ends(MeaningProgram program, IReadOnlyList<int> starts, int block)
    {
        var last = block + 1 < starts.Count ? starts[block + 1] - 1 : program.Operations.Count - 1;
        var operation = program.Operations[last];
        if (LeavesWalk(operation)) return true;

        var successors = operation.Control.Successors;
        var into = successors.Count > 0 ? successors[0].Target : last + 1;
        foreach (var start in starts)
            if (start == into)
                return false;

        throw new EmissionException(
            $"Block {block} sends control to operation {into} that begins no block of this program.");
    }
}
