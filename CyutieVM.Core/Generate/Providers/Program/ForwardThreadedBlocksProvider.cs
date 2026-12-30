using CyutieVM.Core.EGraph;
using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Providers.Program;

/// <summary>
/// Encodes a program as routines that take the position. A block that leaves forward reaches its successor itself.
/// </summary>
internal sealed partial class ForwardThreadedBlocksProvider : IProgramForm
{
    public const string Name = "forward-threaded-blocks";

    /// <summary>
    /// The number of eighths of the blocks leaving forward to one successor that reach it themselves.
    /// </summary>
    public const string ThreadedShare = "threaded-share";

    private const string Encoding = "encoding";

    private const string RunsThreadedForward = "runs-threaded-forward";

    private const long Eighths = 8;

    private const long LeastShare = 2;

    private const ulong Domain = 0x46_4F_52_57_41_52_44_53UL;

    private const ulong Threading = 0x54_48_52_45_41_44_45_44UL;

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
                    FormParameters.None.WithChoice(Encoding, RunsThreadedForward),
                    words,
                    chosenSoFar.Set.Needed.Blocks),
                words)
            .WithNumber(ThreadedShare, LeastShare + (long)(words.Next() % (Eighths - LeastShare + 1)));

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

    /// <summary>Returns a value no block has. It ends a walk over a program.</summary>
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
        Written(
            program,
            variant,
            target,
            parameters,
            stands,
            (int)parameters.Number(PositionRuns.ClusterBlocks),
            parameters.Number(ThreadedShare));

        return null;
    }

    private static void Written(
        MeaningProgram program,
        VariantAssignment variant,
        IEngineTarget target,
        FormParameters parameters,
        IOperationSink stands,
        int bound,
        long share)
    {
        var starts = PlacedBlocks.Cut(program, parameters, Name);
        var runs = PositionRuns.Runs(program, starts, variant, bound, Name);
        var numbers = PositionRuns.Numbers(starts, variant, parameters, Name);
        var routines = PositionRuns.Write(
            program, starts, runs, numbers, Threads(program, starts, variant, share), variant, target, parameters, stands);

        stands.RegisterPositionRoutine(numbers, routines[0]);
    }

    private static IReadOnlyDictionary<int, int> Threads(
        MeaningProgram program, IReadOnlyList<int> starts, VariantAssignment variant, long share)
    {
        var words = new WordStream(
            PlacedBlocks.HeadsOf(variant, variant.SlotOf(starts[0])), Threading ^ unchecked((ulong)program.Id));

        Dictionary<int, int> threads = [];
        for (var block = 0; block < starts.Count; block++)
        {
            if (Forward(program, starts, block) is not { } into) continue;
            if ((long)(words.Next() % Eighths) >= share) continue;

            threads[block] = into;
        }

        return threads;
    }

    private static int? Forward(MeaningProgram program, IReadOnlyList<int> starts, int block)
    {
        var last = (block + 1 < starts.Count ? starts[block + 1] : program.Operations.Count) - 1;
        var operation = program.Operations[last];
        if (RecoveredOperations.LeavesWalk(operation)) return null;

        var successors = operation.Control.Successors;
        int destination;
        if (successors.Count == 0) destination = last + 1;
        else if (successors.Count == 1 && successors[0].Condition is null) destination = successors[0].Target;
        else return null;

        if (destination <= last) return null;

        for (var into = block + 1; into < starts.Count; into++)
            if (starts[into] == destination)
                return into;

        return null;
    }
}
