using CyutieVM.Core.EGraph;
using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Providers.Masking;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Providers.Store;

/// <summary>
/// Keeps the low temporaries in host locations distinguished by halves and every other location in cells.
/// </summary>
internal sealed partial class LocalsByHalvesProvider : IStoreForm
{
    public const string Name = "locals-by-halves-and-cells";

    public const string LocalClass = "host-local";

    public const string CellClass = "cell";

    private const string AddressableLocations = "addressable-locations";

    private const string StoresValue = "holds-a-word";

    private const string PreRelatedLocations = "holds-a-related-word";

    private const string RoleRun = "roles";

    private const string InLocalsRoutine = "inNamedHalves";
    private const string ReadsRoutine = "readsByHalves";
    private const string WritesRoutine = "writesByHalves";
    private const string ConstantsRoutine = "readsAConstantByHalves";

    private const string ReadDirection = "read";

    private const string WriteDirection = "write";

    private const string Holding = "holding";
    private const string Locals = "locals";
    private const string Cells = "cells";
    private const string RoleLocations = "role-locations";

    private const string LocationBits = "location-bits";

    private const string HalvedLocalsBesideCells = "halved-locals-beside-cells";

    private const int LeastLocals = 24;

    private const int LocalSpan = 25;

    private const int LeastRoles = 2;

    private const int RoleSpan = 4;

    private const ulong Domain = 0x48_41_4C_56_45_53_4C_43UL;

    private static readonly MeaningType Word = WordMasks.Word;

    public Requirement Requirement => Requirement.Store;

    public string Form => Name;

    public IReadOnlyCollection<string> Capabilities { get; } =
        [AddressableLocations, PreRelatedLocations, StoresValue];

    /// <inheritdoc />
    public bool EmitsPerSlot => false;

    public IReadOnlyCollection<ENodeOp> PricedOperations { get; } = [ENodeOp.Load, ENodeOp.Store];

    public IReadOnlyList<FormNeed> Requires { get; } =
    [
        new FormNeed(Requirement.ExtentAndLifetime, "addressable-space"),
        new FormNeed(Requirement.Masking, MaskingSites.InvertibleRelation),
        new FormNeed(Requirement.Masking, MaskingSites.DerivedRunCapability),
        new FormNeed(Requirement.Masking, MaskingSites.StoredKeysCapability),
        new FormNeed(Requirement.Seed, MaskingSites.DerivesWords)
    ];

    public FormChoice Choose(ulong seed, FormDescription chosenSoFar)
    {
        var extent = StoredClasses.ExtentOf(chosenSoFar);
        var granted = chosenSoFar.Of(Requirement.ExtentAndLifetime).Parameters;
        var words = new WordStream(seed, Domain);
        var temporaries = extent.Bound(LifetimeClass.Temporary, granted);
        if (temporaries < LeastLocals + 1)
            throw new FormCompositionException(
                $"The chosen Extent form bounds the temporary class at {temporaries} but this form names at least "
                + $"{LeastLocals} of them with room above them for one it keeps in a cell.");

        // The bound stays below the class size to give a temporary past the named run a cell of its own class.
        var locals = Math.Min(LeastLocals + (long)(words.Next() % LocalSpan), temporaries - 1);

        var parameters = FormParameters.None
            .WithChoice(Holding, HalvedLocalsBesideCells)
            .WithNumber(Locals, locals)
            .WithNumber(Cells, StoredClasses.CellsOver(extent, granted))
            .WithNumber(LocationBits, Word.Bits)
            .WithNumber(RoleLocations, LeastRoles + (long)(words.Next() % RoleSpan));

        var storages = RelationStorages.Of(chosenSoFar);
        var reading = PortDivision.Choose(words, locals, StoredClasses.Every, storages);
        parameters = reading.Record(parameters, ReadDirection);
        parameters = PortDivision.Choose(words, locals, StoredClasses.Every, storages, reading)
            .Record(parameters, WriteDirection);
        parameters = CellArrays.Sized(parameters, reading, extent, granted);

        foreach (var lifetime in StoredClasses.Every)
            parameters = parameters.WithNumber(
                StoredClasses.Bounded(lifetime), extent.Bound(lifetime, granted));

        foreach (var capability in Capabilities) parameters = parameters.Publishing(capability);

        return new FormChoice(Requirement, Form, parameters);
    }

    public IReadOnlyDictionary<ENodeOp, int> CostOf(FormParameters parameters)
    {
        return new Dictionary<ENodeOp, int>
        {
            [ENodeOp.Load] = 1 + Halvings(Division(parameters, ReadDirection)),
            [ENodeOp.Store] = 2 + Halvings(Division(parameters, WriteDirection))
        };
    }

    public int Bound(LifetimeClass lifetime, FormParameters parameters)
    {
        return (int)parameters.Number(StoredClasses.Bounded(lifetime));
    }

    public int Roles(FormParameters parameters)
    {
        return (int)parameters.Number(RoleLocations);
    }

    public IReadOnlyDictionary<MeaningValue, ValuePlacement> Place(
        PlacementRequest request, FormParameters parameters)
    {
        Dictionary<MeaningValue, ValuePlacement> placements = [];
        Dictionary<LifetimeClass, long> next = [];
        var temporaries = request.Values.LongCount(static value => value.Lifetime is LifetimeClass.Temporary);
        var division = Division(parameters, ReadDirection);
        var spread = division.CanDistribute(temporaries);
        var nth = 0L;
        foreach (var value in request.Values.OrderBy(static value => value.Id))
        {
            if (value.Lifetime is LifetimeClass.Constant) continue;

            if (spread && value.Lifetime is LifetimeClass.Temporary)
            {
                var spaced = division.GroupBlocks(nth++, request.Program.Id);
                placements[value] = new ValuePlacement(value, Classed(value.Lifetime, spaced, parameters), spaced);

                continue;
            }

            var at = Taken(next, value.Lifetime, parameters);
            placements[value] = new ValuePlacement(value, Classed(value.Lifetime, at, parameters), at);
        }

        return placements;
    }

    public int? ArrayOf(LifetimeClass lifetime, FormParameters parameters)
    {
        return Division(parameters, ReadDirection).ArrayOfClass(lifetime);
    }

    public int StorageOf(LifetimeClass lifetime, ulong position, FormParameters parameters)
    {
        return Division(parameters, ReadDirection).StorageOf(lifetime, position);
    }

    public MeaningValue WriteRead(
        ApiMethod reads, ValuePlacement from, IEngineTarget target, FormParameters parameters)
    {
        AssertPlaced(from, parameters);

        return StoredClasses.Reading(reads, from, target);
    }

    public void WriteWrite(
        ApiMethod writes,
        MeaningValue word,
        ValuePlacement to,
        IEngineTarget target,
        FormParameters parameters)
    {
        AssertPlaced(to, parameters);

        StoredClasses.Writing(writes, word, to, target);
    }

    public void WriteLive(
        FormDescription description,
        ApiState held,
        MeaningValue related,
        ValuePlacement to,
        IEngineTarget target,
        FormParameters parameters)
    {
        AssertWritten(to, parameters);

        target.Write(held, related, target.Constant(Word, StoredClasses.AddressOf(description, to)));
    }

    public void WriteLiveRun(
        FormDescription description,
        ApiState held,
        IReadOnlyList<long> related,
        IReadOnlyList<ValuePlacement> to,
        IEngineTarget target,
        FormParameters parameters)
    {
        foreach (var placement in to) AssertWritten(placement, parameters);

        StoredClasses.PutRun(description, held, related, to, target);
    }

    private static PortDivision Division(FormParameters parameters, string direction)
    {
        return PortDivision.ReadFrom(parameters, direction, parameters.Number(Locals));
    }

    private static int Halvings(PortDivision division)
    {
        var widest = 0L;
        for (var port = 0; port < division.Count; port++)
            widest = Math.Max(widest, division.To(port) - division.From(port));

        var halvings = 0;
        while (1L << halvings < widest) halvings++;

        return halvings;
    }

    private static void AssertWritten(ValuePlacement to, FormParameters parameters)
    {
        var position = to.Word();
        if (InLocals(to.Value.Lifetime, position, parameters))
            throw new EmissionException(
                $"The Store form '{Name}' makes the {StoredClasses.Named(to.Value.Lifetime)} class location {position} "
                + "one of the host's own. A program writes such a location before it reads one and no value the "
                + "compiler relates is placed there.");

        var bound = (ulong)parameters.Number(StoredClasses.Bounded(to.Value.Lifetime));
        if (position < bound) return;

        throw new EmissionException(
            $"{to} names position {position} of a class this form bounds at {bound}.");
    }

    private static bool InLocals(LifetimeClass lifetime, ulong position, FormParameters parameters)
    {
        return lifetime is LifetimeClass.Temporary && position < (ulong)parameters.Number(Locals);
    }

    private static string Classed(LifetimeClass lifetime, ulong position, FormParameters parameters)
    {
        return InLocals(lifetime, position, parameters) ? LocalClass : CellClass;
    }

    private static ulong Taken(
        Dictionary<LifetimeClass, long> next, LifetimeClass lifetime, FormParameters parameters)
    {
        var bound = parameters.Number(StoredClasses.Bounded(lifetime));
        var at = next.GetValueOrDefault(lifetime);
        if (at >= bound)
            throw new FormCompositionException(
                $"The Store form '{Name}' has {bound} locations of the {StoredClasses.Named(lifetime)} class but this "
                + "program needs one more.");

        next[lifetime] = at + 1;

        return (ulong)at;
    }

    private static void AssertPlaced(ValuePlacement placement, FormParameters parameters)
    {
        if (placement.Value.Lifetime is LifetimeClass.Constant)
            throw new EmissionException(
                $"The Store form '{Name}' has no location for a constant because a constant is the number itself.");

        var position = placement.Word();
        var bound = (ulong)parameters.Number(StoredClasses.Bounded(placement.Value.Lifetime));
        if (position >= bound)
            throw new EmissionException(
                $"{placement} names position {position} of a class this form bounds at {bound}.");

        var named = Classed(placement.Value.Lifetime, position, parameters);
        if (!string.Equals(placement.Where, named, StringComparison.Ordinal))
            throw new EmissionException(
                $"{placement} is in the {named} class and declares the {placement.Where} class.");
    }
}
