using CyutieVM.Core.EGraph;
using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Providers.Masking;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Providers.Store;

internal sealed partial class OperandStackAndCellsProvider : IStoreForm, IFramesTemporaries, IPushesTemporaries
{
    public const string Name = "operand-stack-and-cells";

    public const string StackClass = "stack-slot";

    public const string CellClass = "cell";

    /// <summary>The number of lowest depths in which no program is placed.</summary>
    public const int Reserved = 32;

    public const string TopLocation = "operand-stack-top";

    public const string PushedLocation = "operand-stack-pushed";

    private const string AddressableLocations = "addressable-locations";

    private const string StoresValue = "holds-a-word";

    private const string PreRelatedLocations = "holds-a-related-word";

    private const string StackRunName = "operand-stack";
    private const string RoleRun = "roles";
    private const string InStackRoutine = "inStack";
    private const string BaseRoutine = "stackBase";
    private const string ReadsRoutine = "reads";
    private const string WritesRoutine = "writes";
    private const string ConstantsRoutine = "readsAConstantFromCells";
    private const string ClimbRoutine = "stackClimb";
    private const string AboveRoutine = "stackAbove";
    private const string DropRoutine = "stackDrop";
    private const string PushRoutine = "stackPush";
    private const string PeekRoutine = "stackPeek";

    private const string ReadDirection = "read";

    private const string WriteDirection = "write";

    private const string Holding = "holding";
    private const string Positions = "positions";
    private const string Cells = "cells";
    private const string RoleLocations = "role-locations";
    private const string StackWords = "stack-words";
    private const string PushLevels = "push-levels";
    private const string PushCopies = "push-copies";
    private const string PushSwaps = "push-swaps";

    private const string LocationBits = "location-bits";

    private const string StackOverCells = "stack-over-cells";

    private const int LeastRoles = 2;

    private const int RoleSpan = 4;

    private const int LeastLevels = 3;

    private const int LevelSpan = 8;

    private const int ReentryWalks = 1024;

    private const long MostWords = 4_000_000;

    private const ulong Domain = 0x53_54_41_43_4B_43_45_4CUL;

    private static readonly MeaningType Word = WordMasks.Word;

    private static readonly IReadOnlyList<LifetimeClass> InCells =
        [.. StoredClasses.Every.Where(static lifetime => lifetime is not LifetimeClass.Temporary)];

    private static readonly IReadOnlyDictionary<ENodeOp, int> Prices = new Dictionary<ENodeOp, int>
    {
        [ENodeOp.Load] = 2,
        [ENodeOp.Store] = 3
    };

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
        if (temporaries < Reserved + 2)
            throw new FormCompositionException(
                $"The chosen Extent form bounds the temporary class at {temporaries}. This form keeps {Reserved} "
                + "depths for a form above and places a program in the rest.");

        var storages = RelationStorages.Of(chosenSoFar);
        var reading = PortDivision.Choose(words, temporaries, InCells, storages);
        var writing = PortDivision.Choose(words, temporaries, InCells, storages, reading);

        var parameters = FormParameters.None
            .WithChoice(Holding, StackOverCells)
            .WithNumber(Positions, temporaries)
            .WithNumber(Cells, StoredClasses.CellsOver(extent, granted))
            .WithNumber(LocationBits, Word.Bits)
            .WithNumber(RoleLocations, LeastRoles + (long)(words.Next() % RoleSpan))
            .WithNumber(StackWords, WordsFor(chosenSoFar.Set, temporaries))
            .WithNumber(PushLevels, LeastLevels + (long)(words.Next() % LevelSpan))
            .WithNumber(PushCopies, (long)(words.Next() % 2))
            .WithNumber(PushSwaps, (long)(words.Next() % 2));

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
        Dictionary<MeaningValue, ValuePlacement> placements = [];
        Dictionary<LifetimeClass, long> next = [];
        Dictionary<MeaningValue, long> depths = [];
        var bound = parameters.Number(Positions);
        foreach (var value in request.Values.OrderBy(static value => value.Id))
        {
            if (value.Lifetime is LifetimeClass.Constant) continue;

            if (value.Lifetime is not LifetimeClass.Temporary)
            {
                placements[value] = new ValuePlacement(value, CellClass, Taken(next, value.Lifetime, parameters));

                continue;
            }

            HashSet<long> held = [];
            if (request.Interferes.TryGetValue(value, out var clashing))
                foreach (var other in clashing)
                    if (depths.TryGetValue(other, out var depth))
                        held.Add(depth);

            var lowest = (long)Reserved;
            while (held.Contains(lowest)) lowest++;

            if (lowest >= bound)
                throw new FormCompositionException(
                    $"The Store form '{Name}' has {bound} positions of the temporary class but this program needs "
                    + $"{lowest + 1} above a band of {Reserved}.");

            depths[value] = lowest;
            placements[value] = new ValuePlacement(value, StackClass, (ulong)lowest);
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

    public long FrameOf(IEnumerable<ValuePlacement> placements, bool pushes)
    {
        var frame = 0L;
        foreach (var placement in placements)
            if (string.Equals(placement.Where, StackClass, StringComparison.Ordinal))
                frame = Math.Max(frame, (long)placement.Word() + 1);

        return pushes ? Math.Max(frame, Reserved + 1) : frame;
    }

    public int HeightOf(FormParameters parameters)
    {
        return (int)parameters.Number(PushLevels);
    }

    public bool CopiesIn(FormParameters parameters)
    {
        return parameters.Number(PushCopies) == 1;
    }

    public bool SwapsIn(FormParameters parameters)
    {
        return parameters.Number(PushSwaps) == 1;
    }

    public void WriteSwap(IEngineTarget target, int slot)
    {
        var newest = WritePeek(target, slot, 0);
        var second = WritePeek(target, slot - 1, 1);
        WriteDrop(target, 2);
        WritePush(target, slot - 1, newest);
        WritePush(target, slot, second);
    }

    public void WritePush(IEngineTarget target, int slot, MeaningValue word)
    {
        StoreSite.Push(
            target,
            Routine(target, PushRoutine),
            target.Constant(Word, StoredClasses.Ordinal(LifetimeClass.Temporary)),
            target.Constant(Word, slot),
            word);
    }

    public MeaningValue WritePeek(IEngineTarget target, int slot, int depth)
    {
        return StoreSite.Peek(
            target,
            Routine(target, PeekRoutine),
            target.Constant(Word, StoredClasses.Ordinal(LifetimeClass.Temporary)),
            target.Constant(Word, slot),
            target.Constant(Word, depth));
    }

    public void WriteDrop(IEngineTarget target, int count)
    {
        target.Call(Routine(target, DropRoutine), [target.Constant(Word, count)]);
    }

    public MeaningValue WriteTop(IEngineTarget target)
    {
        return target.Read(Top(target));
    }

    public void WriteEnter(IEngineTarget target, long frame)
    {
        var top = Top(target);
        target.Write(top, target.Compute(MeaningEffect.Add, Word, [target.Read(top), target.Constant(Word, frame)]));
    }

    public void WriteLeave(IEngineTarget target, long frame)
    {
        var top = Top(target);
        target.Write(
            top, target.Compute(MeaningEffect.Subtract, Word, [target.Read(top), target.Constant(Word, frame)]));
    }

    public void WriteRestore(IEngineTarget target, MeaningValue top)
    {
        target.Write(Top(target), top);
        target.Write(Pushed(target), target.Constant(Word, 0));
    }

    public void WriteRoom(IEngineTarget target, long frame, FormParameters parameters)
    {
        var state = Top(target);
        var words = (parameters.Number(StackWords) - parameters.Number(Positions)) + 1;
        var fits = target.Label();
        var above = target.Compute(MeaningEffect.Add, Word, [target.Read(state), target.Constant(Word, frame)]);
        target.GoToWhen(target.Compare(MeaningRelation.Less, above, target.Constant(Word, words)), true, fits);
        EngineRefusal.Raise(target, EngineRefusal.NoActivationRoom);
        target.Mark(fits);
    }

    private static long WordsFor(RequirementSet set, long temporaries)
    {
        var nesting = Math.Min(set.ActivationBound, set.Needed.Nested);
        var walks = nesting < ProgramFacts.UnboundedActivation ? nesting + ProgramDriver.NestedBeyond + 1L : ReentryWalks;
        var words = Math.Min(temporaries * walks, MostWords);

        return words + temporaries;
    }

    private static PortDivision Division(FormParameters parameters, string direction)
    {
        return PortDivision.ReadFrom(parameters, direction, parameters.Number(Positions));
    }

    private static ApiState Top(IEngineTarget target)
    {
        return target.States.FirstOrDefault(state => string.Equals(state.Name, TopLocation, StringComparison.Ordinal))
               ?? throw new EmissionException($"The Store form '{Name}' declared no location for its stack pointer.");
    }

    private static ApiState Pushed(IEngineTarget target)
    {
        return target.States.FirstOrDefault(state => string.Equals(state.Name, PushedLocation, StringComparison.Ordinal))
               ?? throw new EmissionException($"The Store form '{Name}' declared no location for its pushed count.");
    }

    private static ApiMethod Routine(IEngineTarget target, string name)
    {
        return target.Routines.FirstOrDefault(routine => string.Equals(routine.Name, name, StringComparison.Ordinal))
               ?? throw new EmissionException($"The Store form '{Name}' declared no routine called '{name}'.");
    }

    private static string Classed(LifetimeClass lifetime)
    {
        return lifetime is LifetimeClass.Temporary ? StackClass : CellClass;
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

    private static void AssertWritten(ValuePlacement to, FormParameters parameters)
    {
        if (to.Value.Lifetime is LifetimeClass.Temporary)
            throw new EmissionException(
                $"The Store form '{Name}' keeps the temporary class on its stack. A program writes it before it reads "
                + "it and no value the compiler relates is placed there.");

        var position = to.Word();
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

        var named = Classed(placement.Value.Lifetime);
        if (!string.Equals(placement.Where, named, StringComparison.Ordinal))
            throw new EmissionException(
                $"{placement} is in the {named} class and declares the {placement.Where} class.");
    }
}
