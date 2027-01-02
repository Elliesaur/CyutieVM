using CyutieVM.Core.EGraph;
using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Providers.Program;

/// <summary>Deals the blocks of a program out to routines that take the position.</summary>
internal abstract partial class DealtBlocksProvider : IProgramForm
{
    private const string Encoding = "encoding";

    private const string BlockRoutinesCapability = "routines-dealt-the-blocks";

    private const string RecoverOperationRoutine = "recoversAnOperation";
    private const string ReachOperationRoutine = "reachesAnOperation";

    private const string BlockAt = "blockAt";

    private const string ClosesOverBlocks = "closesOverBlocks";

    private static readonly MeaningType Word = PlacedBlocks.Word;

    public Requirement Requirement => Requirement.Program;

    public abstract string Form { get; }

    public IReadOnlyCollection<string> Capabilities { get; } =
        [RecoveredOperations.RecoversOperations];

    /// <inheritdoc />
    public bool EmitsPerSlot => true;

    public IReadOnlyCollection<ENodeOp> PricedOperations { get; } = [];

    public IReadOnlyList<FormNeed> Requires { get; } =
        [new FormNeed(Requirement.Store, RecoveredOperations.AddressableLocations)];

    public virtual bool CallsByBook => false;

    /// <summary>Gets whether two routines share a body. Each of them has one block then.</summary>
    protected virtual bool SharesBodies => false;

    protected abstract ulong Domain { get; }

    public FormChoice Choose(ulong seed, FormDescription chosenSoFar)
    {
        var words = new WordStream(seed, Domain);
        var parameters = PositionRuns.AddMaxBlocks(
            PlacedBlocks.Chosen(
                FormParameters.None.WithChoice(Encoding, BlockRoutinesCapability),
                words,
                chosenSoFar.Set.Needed.Blocks),
            words);

        foreach (var capability in Capabilities) parameters = parameters.Publishing(capability);

        return new FormChoice(Requirement, Form, parameters) { EmitsPerSlot = EmitsPerSlot };
    }

    public IReadOnlySet<MeaningEffect> Recovers(FormParameters parameters)
    {
        return RecoveredOperations.Every;
    }

    public void WriteRecovers(
        IReadOnlyList<ApiMethod> family,
        long position,
        MeaningOp operation,
        VariantAssignment variant,
        int operationIndex,
        IEngineTarget target,
        FormParameters parameters) =>
        BlockRoutines.WriteRecovers(family, position, operation, variant, operationIndex, target, parameters);

    public long NameOf(ProgramLayout laid, int program, FormParameters parameters)
    {
        return PlacedBlocks.NameOf(program, Form);
    }

    /// <summary>Returns a value no block has. It ends a walk over the chain.</summary>
    public long EndedAt(FormParameters parameters)
    {
        return PlacedBlocks.Ended(parameters);
    }

    public long PositionOf(
        ProgramLayout laid,
        MeaningProgram program,
        int operation,
        VariantAssignment variant,
        FormParameters parameters) =>
        BlockRoutines.PositionOf(laid, program, operation, variant, parameters, Form);

    public IReadOnlyDictionary<ENodeOp, int> CostOf(FormParameters parameters)
    {
        return PlacedBlocks.Prices;
    }

    public ApiMethod? Write(
        ProgramLayout laid,
        MeaningProgram program,
        VariantAssignment variant,
        IEngineTarget target,
        FormParameters parameters,
        HostWords puts,
        IOperationSink stands)
    {
        var starts = PlacedBlocks.Cut(program, parameters, Form);
        var groups = GroupBlocks(program, starts, variant, parameters);
        var numbers = PositionRuns.Numbers(starts, variant, parameters, Form);
        var results = new long[starts.Count];
        for (var block = 0; block < starts.Count; block++)
            results[block] = RecoveredOperations.Ends(program, starts, block)
                ? PlacedBlocks.Ended(parameters)
                : numbers[block];

        var routines = BlockRoutines.Write(
            ClosesOverBlocks, program, starts, groups, numbers, results, variant, target, stands,
            CallsByBook || SharesBodies);
        if (SharesBodies)
            for (var group = 0; group < groups.Count; group++)
                target.ShareBody(routines[group], numbers[groups[group][0]]);

        return null;
    }

    /// <summary>Returns the most blocks of one routine.</summary>
    protected virtual int MostBlocks(FormParameters parameters)
    {
        return (int)parameters.Number(PositionRuns.ClusterBlocks);
    }

    private IReadOnlyList<IReadOnlyList<int>> GroupBlocks(
        MeaningProgram program, IReadOnlyList<int> starts, VariantAssignment variant, FormParameters parameters)
    {
        return BlockRoutines.Deal(program, starts, variant, MostBlocks(parameters), Form);
    }
}
