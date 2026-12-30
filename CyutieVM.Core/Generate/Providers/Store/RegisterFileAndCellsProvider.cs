using CyutieVM.Core.EGraph;
using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Providers.Masking;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Providers.Store;

/// <summary>Keeps the low temporaries in a register file and every other location in cells.</summary>
internal sealed partial class RegisterFileAndCellsProvider : IStoreForm
{
    public const string Name = "register-file-and-cells";

    public const string RegisterClass = "register";

    /// <summary>The class of location of a value that has no register.</summary>
    public const string CellClass = "cell";

    private const string AddressableLocations = "addressable-locations";

    private const string StoresValue = "holds-a-word";

    private const string PreRelatedLocations = "holds-a-related-word";

    private const string FileRun = "file";
    private const string RoleRun = "roles";
    private const string InFileRoutine = "inFile";
    private const string ReadsRoutine = "reads";
    private const string WritesRoutine = "writes";
    private const string ConstantsRoutine = "readsAConstantFromCells";

    private const string ReadDirection = "read";

    private const string WriteDirection = "write";

    private const string Holding = "holding";
    private const string Locations = "locations";
    private const string Cells = "cells";
    private const string RoleLocations = "role-locations";

    private const string LocationBits = "location-bits";

    private const string FileOverCells = "file-over-cells";

    private const int LeastFile = 48;

    private const int FileSpan = 17;

    private const int LeastRoles = 2;

    private const int RoleSpan = 4;

    private const ulong Domain = 0x46_49_4C_45_43_45_4C_4CUL;

    private static readonly IReadOnlyDictionary<ENodeOp, int> Prices = new Dictionary<ENodeOp, int>
    {
        [ENodeOp.Load] = 1,
        [ENodeOp.Store] = 2
    };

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
        if (temporaries < LeastFile + 2)
            throw new FormCompositionException(
                $"The chosen Extent form bounds the temporary class at {temporaries} but this form has at least "
                + $"{LeastFile} of them with room above the file for one it has no register for.");

        // The bound leaves two locations of the class for temporaries that have no register.
        var file = Math.Min(LeastFile + (long)(words.Next() % FileSpan), temporaries - 2);
        var roles = LeastRoles + (long)(words.Next() % RoleSpan);

        // Each write port has the bank that the read port of the same number reads.
        var storages = RelationStorages.Of(chosenSoFar);
        var reading = PortDivision.Choose(words, file, StoredClasses.Every, storages);
        var writing = PortDivision.Choose(words, file, StoredClasses.Every, storages, reading);

        var parameters = FormParameters.None
            .WithChoice(Holding, FileOverCells)
            .WithNumber(Locations, file)
            .WithNumber(Cells, StoredClasses.CellsOver(extent, granted))
            .WithNumber(LocationBits, Word.Bits)
            .WithNumber(RoleLocations, roles);

        parameters = reading.Record(parameters, ReadDirection);
        parameters = writing.Record(parameters, WriteDirection);
        parameters = CellArrays.Sized(parameters, reading, extent, granted);

        foreach (var lifetime in StoredClasses.Every)
            parameters = parameters.WithNumber(
                StoredClasses.Bounded(lifetime), extent.Bound(lifetime, granted));

        foreach (var capability in Capabilities) parameters = parameters.Publishing(capability);

        return new FormChoice(Requirement, Form, parameters);
    }

    public IReadOnlyDictionary<ENodeOp, int> CostOf(FormParameters parameters)
    {
        return Prices;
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
        var count = parameters.Number(Locations);
        List<byte> file = [];
        for (var register = 0; register < count; register++) file.Add((byte)register);

        List<MeaningValue> temporaries = [];
        Dictionary<MeaningValue, ValuePlacement> placements = [];
        Dictionary<LifetimeClass, long> next = [];
        foreach (var value in request.Values.OrderBy(static value => value.Id))
        {
            if (value.Lifetime is LifetimeClass.Constant) continue;
            if (value.Lifetime is LifetimeClass.Temporary)
            {
                temporaries.Add(value);

                continue;
            }

            placements[value] = new ValuePlacement(value, CellClass, Taken(next, value.Lifetime, parameters));
        }

        var placed = PlaceByInterference(
            temporaries, request.Interferes, new Dictionary<MeaningValue, byte>(),
            new RegisterFileInfo { Allocatable = file });

        var division = Division(parameters, ReadDirection);
        foreach (var (value, register) in placed.Registers)
            placements[value] = new ValuePlacement(value, RegisterClass, division.GroupBlocks(register, request.Program.Id));

        foreach (var (value, cell) in placed.Cells)
            placements[value] = new ValuePlacement(
                value, CellClass, Spilled(cell, count, parameters));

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
        return PortDivision.ReadFrom(parameters, direction, parameters.Number(Locations));
    }

    private static bool InFile(LifetimeClass lifetime, ulong position, FormParameters parameters)
    {
        return lifetime is LifetimeClass.Temporary && position < (ulong)parameters.Number(Locations);
    }

    private static string Classed(LifetimeClass lifetime, ulong position, FormParameters parameters)
    {
        return InFile(lifetime, position, parameters) ? RegisterClass : CellClass;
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

    private static ulong Spilled(int cell, long file, FormParameters parameters)
    {
        var at = file + cell;
        var bound = parameters.Number(StoredClasses.Bounded(LifetimeClass.Temporary));
        if (at >= bound)
            throw new FormCompositionException(
                $"The Store form '{Name}' has {bound} locations of the temporary class but this program needs "
                + $"{at + 1}.");

        return (ulong)at;
    }

    private static void AssertWritten(ValuePlacement to, FormParameters parameters)
    {
        var position = to.Word();
        if (InFile(to.Value.Lifetime, position, parameters))
            throw new EmissionException(
                $"The Store form '{Name}' places the {StoredClasses.Named(to.Value.Lifetime)} class location "
                + $"{position} in its file. A program writes such a location before it reads one and no value the "
                + "compiler relates is placed there.");

        var bound = (ulong)parameters.Number(StoredClasses.Bounded(to.Value.Lifetime));
        if (position < bound) return;

        throw new EmissionException(
            $"{to} names position {position} of a class this form bounds at {bound}.");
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
