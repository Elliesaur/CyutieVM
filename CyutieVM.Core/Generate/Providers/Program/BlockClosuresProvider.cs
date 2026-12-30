using CyutieVM.Core.EGraph;
using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Providers.Program;

/// <summary>
/// Encodes a program as host routines that take the position. Each routine closes over its own share of the blocks.
/// </summary>
internal sealed partial class BlockClosuresProvider : IProgramForm
{
    public const string Name = "block-closures";

    private const string Encoding = "encoding";

    private const string BlockRoutinesCapability = "routines-dealt-the-blocks";

    private const string RecoverOperationRoutine = "recoversAnOperation";
    private const string ReachOperationRoutine = "reachesAnOperation";

    private const string BlockAt = "blockAt";

    private const string ClosesOverBlocks = "closesOverBlocks";

    private const ulong Domain = 0x42_4C_4F_43_4B_53_4F_46UL;

    private static readonly MeaningType Word = PlacedBlocks.Word;

    public Requirement Requirement => Requirement.Program;

    public string Form => Name;

    public IReadOnlyCollection<string> Capabilities { get; } =
        [RecoveredOperations.RecoversOperations];

    /// <inheritdoc />
    public bool EmitsPerSlot => true;

    public IReadOnlyCollection<ENodeOp> PricedOperations { get; } = [];

    public IReadOnlyList<FormNeed> Requires { get; } =
        [new FormNeed(Requirement.Store, RecoveredOperations.AddressableLocations)];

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
        return PlacedBlocks.NameOf(program, Name);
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
        BlockRoutines.PositionOf(laid, program, operation, variant, parameters, Name);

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
        var starts = PlacedBlocks.Cut(program, parameters, Name);
        var groups = GroupBlocks(program, starts, variant, parameters);
        var numbers = PositionRuns.Numbers(starts, variant, parameters, Name);
        var results = new long[starts.Count];
        for (var block = 0; block < starts.Count; block++)
            results[block] = RecoveredOperations.Ends(program, starts, block)
                ? PlacedBlocks.Ended(parameters)
                : numbers[block];

        BlockRoutines.Write(ClosesOverBlocks, program, starts, groups, numbers, results, variant, target, stands);

        return null;
    }

    private static IReadOnlyList<IReadOnlyList<int>> GroupBlocks(
        MeaningProgram program, IReadOnlyList<int> starts, VariantAssignment variant, FormParameters parameters)
    {
        return BlockRoutines.Deal(program, starts, variant, (int)parameters.Number(PositionRuns.ClusterBlocks), Name);
    }
}
