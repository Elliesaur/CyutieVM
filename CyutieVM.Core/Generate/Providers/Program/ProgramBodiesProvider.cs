using CyutieVM.Core.EGraph;
using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Providers.Program;

/// <summary>Encodes a program as host routines that take the current position. Each contains a run of blocks.</summary>
internal sealed partial class ProgramBodiesProvider : IProgramForm
{
    public const string Name = "program-bodies";

    private const string Encoding = "encoding";

    private const string PositionRoutines = "routines-taking-the-position";

    private const ulong Domain = 0x50_42_4F_44_49_45_53_46UL;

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
                FormParameters.None.WithChoice(Encoding, PositionRoutines),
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
        var runs = PositionRuns.Runs(
            program, starts, variant, (int)parameters.Number(PositionRuns.ClusterBlocks), Name);
        var numbers = PositionRuns.Numbers(starts, variant, parameters, Name);
        var routines = PositionRuns.Write(
            program, starts, runs, numbers, PositionRuns.Unthreaded, variant, target, parameters, stands);

        stands.RegisterPositionRoutine(numbers, routines[0]);

        return null;
    }
}
