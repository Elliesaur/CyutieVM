using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Providers.Masking;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Providers.Store;

internal sealed partial class HostLocalsAndCellsProvider
{
    public void EmitReader(IEngineTarget target, EngineBuild build, FormParameters parameters)
    {
        var addresses = build.ApiOf(Requirement.ExtentAndLifetime).EntryFor("addressable-space");
        var relation = MaskingSites.RelationOf(build);

        build.Publish(
            Requirement.Store, Write(target, addresses, relation, parameters));
    }

    private EngineApi Write(
        IEngineTarget target,
        ApiMethod addresses,
        SiteRelation relation,
        FormParameters parameters)
    {
        var locals = Named(target, parameters);
        var cells = CellArrays.Declared(target, parameters);
        var roles = target.DeclareExtent(RoleRun, Word, (int)parameters.Number(RoleLocations));
        var held = target.DeclareRoutine(InLocalsRoutine, Word, [Word, Word]);
        var reads = target.DeclareRoutine(ReadsRoutine, Word, [Word, Word]);
        var constants = target.DeclareRoutine(ConstantsRoutine, Word, [Word]);
        var writes = target.DeclareRoutine(WritesRoutine, null, [Word, Word, Word]);
        var reading = Division(parameters, ReadDirection);
        var writing = Division(parameters, WriteDirection);
        var hosted = HostLocations.Declare(target);
        List<ApiMethod> readPorts = [];
        List<ApiMethod> writePorts = [];
        for (var port = 0; port < reading.Count; port++)
            readPorts.Add(target.DeclareRoutine($"{ReadsRoutine}{port}", Word, [Word, Word]));

        for (var port = 0; port < writing.Count; port++)
            writePorts.Add(target.DeclareRoutine($"{WritesRoutine}{port}", null, [Word, Word, Word]));

        WriteInLocals(target, held, parameters);
        StorePorts.WriteRouter(target, reads, held, readPorts, reading);
        StorePorts.WriteRouter(target, writes, held, writePorts, writing);
        for (var port = 0; port < reading.Count; port++)
            WriteReads(
                target, readPorts[port], held, addresses, Run(locals, reading, port),
                CellArrays.Of(cells, reading, port));

        for (var port = 0; port < writing.Count; port++)
            WriteWrites(
                target, writePorts[port], held, addresses, Run(locals, writing, port),
                CellArrays.Of(cells, writing, port));

        StorePorts.WriteConstantRead(
            target, constants, addresses, CellArrays.Reached(CellArrays.Of(cells, reading, LifetimeClass.Constant)));
        hosted.Write(target, reads, writes, constants, reading, writing, relation);
        StorePorts.Publish(
            reads, readPorts, reading, relation, hosted.Reads, constants, hosted.Constants, hosted.StoredReads);
        StorePorts.Publish(writes, writePorts, writing, relation, hosted.Writes, carried: hosted.StoredWrites);

        return EngineApi.Empty
            .Exposing(AddressableLocations, [reads, writes])
            .Holding(PreRelatedLocations, cells)
            .Holding(StoresValue, roles);
    }

    private static IReadOnlyList<ApiState> Named(IEngineTarget target, FormParameters parameters)
    {
        List<ApiState> locals = [];
        for (var at = 0; at < parameters.Number(Locals); at++)
            locals.Add(target.DeclareState($"t{at}", Word));

        return locals;
    }

    private static (IReadOnlyList<ApiState> Locals, PortDivision Division, int Port) Run(
        IReadOnlyList<ApiState> locals, PortDivision division, int port)
    {
        var from = division.From(port);
        IReadOnlyList<ApiState> held = [.. locals.Skip((int)from).Take((int)(division.To(port) - from))];

        return (held, division, port);
    }

    private static void WriteInLocals(
        IEngineTarget target, ApiMethod held, FormParameters parameters)
    {
        var (lifetime, position) = target.Begin(held);
        var temporary = WordMasks.Same(
            target, lifetime, target.Constant(Word, StoredClasses.Ordinal(LifetimeClass.Temporary)));

        var inside = WordMasks.AtMost(
            target, position, target.Constant(Word, parameters.Number(Locals) - 1));

        target.Return(WordMasks.Both(target, temporary, inside));
        target.End();
    }

    private static void WriteReads(
        IEngineTarget target,
        ApiMethod reads,
        ApiMethod held,
        ApiMethod addresses,
        (IReadOnlyList<ApiState> Locals, PortDivision Division, int Port) run,
        ApiState? cells)
    {
        var received = target.Begin(reads);
        var (_, position) = received;
        var elsewhere = StorePorts.WriteCellsBranch(target, held, received, run.Division, run.Port);

        Halving(
            target, position, run.Division.From(run.Port), 0, run.Locals.Count,
            at => target.Return(target.Read(run.Locals[at])));

        if (elsewhere is not null)
        {
            target.Mark(elsewhere);
            target.Return(target.Read(CellArrays.Reached(cells), Addressed(target, addresses, received)));
        }

        target.End();
    }

    private static void WriteWrites(
        IEngineTarget target,
        ApiMethod writes,
        ApiMethod held,
        ApiMethod addresses,
        (IReadOnlyList<ApiState> Locals, PortDivision Division, int Port) run,
        ApiState? cells)
    {
        var received = target.Begin(writes);
        var (_, position, word) = received;
        var elsewhere = StorePorts.WriteCellsBranch(target, held, received, run.Division, run.Port);

        Halving(
            target, position, run.Division.From(run.Port), 0, run.Locals.Count,
            at =>
            {
                target.Write(run.Locals[at], word);
                target.Return(null);
            });

        if (elsewhere is not null)
        {
            target.Mark(elsewhere);
            target.Write(CellArrays.Reached(cells), word, Addressed(target, addresses, received));
            target.Return(null);
        }

        target.End();
    }

    private static void Halving(
        IEngineTarget target, MeaningValue position, long origin, int from, int to, Action<int> reached)
    {
        if (to - from == 1)
        {
            reached(from);

            return;
        }

        var middle = from + ((to - from) / 2);
        var upper = target.Label();
        var below = target.Compare(MeaningRelation.Less, position, target.Constant(Word, origin + middle));
        target.GoToWhen(below, false, upper);
        Halving(target, position, origin, from, middle, reached);
        target.Mark(upper);
        Halving(target, position, origin, middle, to, reached);
    }

    private static MeaningValue Addressed(
        IEngineTarget target, ApiMethod addresses, IReadOnlyList<MeaningValue> received)
    {
        return target.Call(addresses, [received[0], received[1]])
               ?? throw new EmissionException(
                   "The address of a location is an integer and this routine returned none.");
    }
}
