using AsmResolver.DotNet;
using CyutieVM.Core.Compile.Scheduling;
using CyutieVM.Core.EGraph;
using CyutieVM.Core.EGraph.Extraction;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Generate.Lift;
using CyutieVM.Core.Select;
using CyutieVM.Core.Select.Registers;
using CyutieVM.Core.Select.Sets;

namespace CyutieVM.Core.Compile;

// Lifts each lowered method into a program that refers to no cell, register, opcode or offset. A method the lift cannot
// express stays CLR code when the build's own engine writes the program.
internal sealed partial class Compiler
{
    public MeaningLiftTally Meaning { get; } = new();

    private void LiftToMeaning(
        LoweredMethod lowered,
        GlobalRegisterAllocation allocation,
        MethodDefinition method,
        int methodProgramIndex,
        bool isEntryMethod,
        MethodRun run)
    {
        var extractor = new Extractor(
            EncodingCostModel.For(Encoder, _engine.Prices), _options.Extraction,
            HardeningFor(methodProgramIndex));

        ThrowIfDeclined(
            MeaningLift.Take(
                run.Tally,
                () => ScheduleLift.FromBlocks(
                    lowered, allocation, extractor, method, methodProgramIndex, isEntryMethod, HostCalls(run),
                    _faults, MachineRecord.CellsOf(method, ObjectShapesFor(run)))));
    }

    private void LiftToMeaning(
        IReadOnlyList<ENode> schedule,
        IReadOnlyDictionary<EClassId, ENode> choices,
        EGraph.EGraph graph,
        int methodProgramIndex,
        bool isEntryMethod,
        int receives,
        IReadOnlyList<bool>? held,
        MethodRun run)
    {
        ThrowIfDeclined(
            MeaningLift.Take(
                run.Tally,
                () => ScheduleLift.FromSchedule(
                    schedule, choices, graph, methodProgramIndex, isEntryMethod, HostCalls(run), _faults, receives,
                    held)));
    }

    private HostCallReading HostCalls(MethodRun run)
    {
        return new HostCallReading(
            run.Numberings.Externals, run.Tally, _options.Boundary, _engine.Accepts, _callees, run.Reads);
    }

    private void ThrowIfDeclined(MeaningLiftOutcome lifted)
    {
        if (_engine.Accepts.MethodWithoutProgram) return;
        if (lifted.Declined is not { } declined) return;

        throw new UnsupportedIlException(
            null,
            $"{declined} This build's engine reads only the program the lift writes. A method the lift cannot write is "
            + "kept as CLR code.",
            new MeaningLiftRefusal(declined));
    }
}
