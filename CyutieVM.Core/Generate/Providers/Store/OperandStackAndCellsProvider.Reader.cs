using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Providers.Masking;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Providers.Store;

internal sealed partial class OperandStackAndCellsProvider
{
    public void EmitReader(IEngineTarget target, EngineBuild build, FormParameters parameters)
    {
        var addresses = build.ApiOf(Requirement.ExtentAndLifetime).EntryFor("addressable-space");

        build.Publish(
            Requirement.Store,
            Write(target, build, addresses, MaskingSites.RelationOf(build), parameters));
    }

    private EngineApi Write(
        IEngineTarget target,
        EngineBuild build,
        ApiMethod addresses,
        SiteRelation relation,
        FormParameters parameters)
    {
        var reading = Division(parameters, ReadDirection);
        var writing = Division(parameters, WriteDirection);
        var stack = target.DeclareExtent(StackRunName, Word, (int)parameters.Number(StackWords));
        var top = target.DeclareState(TopLocation, Word);
        var pushed = target.DeclareState(PushedLocation, Word);
        var coats = TemporaryCoats.Over(target, build, [stack]);
        var cells = CellArrays.Declared(target, parameters);
        var roles = target.DeclareExtent(RoleRun, Word, (int)parameters.Number(RoleLocations));
        var held = target.DeclareRoutine(InStackRoutine, Word, [Word, Word]);
        var based = target.DeclareRoutine(BaseRoutine, Word, []);
        var reads = target.DeclareRoutine(ReadsRoutine, Word, [Word, Word]);
        var constants = target.DeclareRoutine(ConstantsRoutine, Word, [Word]);
        var writes = target.DeclareRoutine(WritesRoutine, null, [Word, Word, Word]);
        var climbs = target.DeclareRoutine(ClimbRoutine, Word, []);
        var above = target.DeclareRoutine(AboveRoutine, Word, [Word]);
        var drops = target.DeclareRoutine(DropRoutine, null, [Word]);
        var pushes = target.DeclareRoutine(PushRoutine, null, [Word, Word, Word]);
        var peeks = target.DeclareRoutine(PeekRoutine, Word, [Word, Word, Word]);
        var hosted = HostLocations.Declare(target);
        List<ApiMethod> readPorts = [];
        List<ApiMethod> writePorts = [];
        for (var port = 0; port < reading.Count; port++)
            readPorts.Add(target.DeclareRoutine($"{ReadsRoutine}{port}", Word, [Word, Word]));

        for (var port = 0; port < writing.Count; port++)
            writePorts.Add(target.DeclareRoutine($"{WritesRoutine}{port}", null, [Word, Word, Word]));

        WriteInStack(target, held, parameters);
        WriteBase(target, based, top, parameters);
        WritePushes(target, climbs, above, drops, pushes, peeks, top, pushed, stack, coats, parameters);
        StorePorts.WriteRouter(target, reads, held, readPorts, reading);
        StorePorts.WriteRouter(target, writes, held, writePorts, writing);
        for (var port = 0; port < reading.Count; port++)
            WriteReads(
                target, readPorts[port], held, based, addresses, stack, coats, reading, port,
                CellArrays.Of(cells, reading, port));

        for (var port = 0; port < writing.Count; port++)
            WriteWrites(
                target, writePorts[port], held, based, addresses, stack, coats, writing, port,
                CellArrays.Of(cells, writing, port));

        StorePorts.WriteConstantRead(
            target, constants, addresses, CellArrays.Reached(CellArrays.Of(cells, reading, LifetimeClass.Constant)));
        hosted.Write(target, reads, writes, constants, reading, writing, relation);
        StorePorts.Publish(
            reads, readPorts, reading, relation, hosted.Reads, constants, hosted.Constants, hosted.StoredReads);
        StorePorts.Publish(writes, writePorts, writing, relation, hosted.Writes, carried: hosted.StoredWrites);
        StoreSite.PublishStack(pushes, peeks, relation, reads, writes);

        return EngineApi.Empty
            .Exposing(AddressableLocations, [reads, writes])
            .Holding(PreRelatedLocations, cells)
            .Holding(StoresValue, roles);
    }

    private static void WriteInStack(
        IEngineTarget target, ApiMethod held, FormParameters parameters)
    {
        var (lifetime, position) = target.Begin(held);
        var temporary = WordMasks.Same(
            target, lifetime, target.Constant(Word, StoredClasses.Ordinal(LifetimeClass.Temporary)));

        var inside = WordMasks.AtMost(
            target, position, target.Constant(Word, parameters.Number(Positions) - 1));

        target.Return(WordMasks.Both(target, temporary, inside));
        target.End();
    }

    private static void WriteBase(IEngineTarget target, ApiMethod based, ApiState top, FormParameters parameters)
    {
        target.Begin(based);
        target.Return(
            target.Compute(
                MeaningEffect.Add, Word, [target.Read(top), target.Constant(Word, parameters.Number(Positions) - 1)]));
        target.End();
    }

    private static void WritePushes(
        IEngineTarget target,
        ApiMethod climbs,
        ApiMethod above,
        ApiMethod drops,
        ApiMethod pushes,
        ApiMethod peeks,
        ApiState top,
        ApiState pushed,
        ApiState stack,
        TemporaryCoats coats,
        FormParameters parameters)
    {
        var first = parameters.Number(Positions) - 1;

        target.Begin(climbs);
        var count = target.Compute(MeaningEffect.Add, Word, [target.Read(pushed), target.Constant(Word, 1)]);
        target.Write(pushed, count);
        var next = target.Compute(MeaningEffect.Add, Word, [target.Read(top), target.Constant(Word, first)]);
        target.Return(target.Compute(MeaningEffect.Add, Word, [next, count]));
        target.End();

        var depth = target.Begin(above)[0];
        var newest = target.Compute(
            MeaningEffect.Add,
            Word,
            [target.Compute(MeaningEffect.Add, Word, [target.Read(top), target.Constant(Word, first)]), target.Read(pushed)]);
        target.Return(target.Compute(MeaningEffect.Subtract, Word, [newest, depth]));
        target.End();

        var dropped = target.Begin(drops)[0];
        target.Write(pushed, target.Compute(MeaningEffect.Subtract, Word, [target.Read(pushed), dropped]));
        target.Return(null);
        target.End();

        var (_, _, word) = target.Begin(pushes);
        var index = target.Call(climbs, [])
                    ?? throw new EmissionException("The index of a pushed entry is an integer and its routine returned none.");

        coats.Write(target, stack, word, index);
        target.Return(null);
        target.End();

        var (_, _, distance) = target.Begin(peeks);
        var found = target.Call(above, [distance])
                    ?? throw new EmissionException("The index of a peeked entry is an integer and its routine returned none.");

        target.Return(coats.Read(target, stack, found));
        target.End();
    }

    private static MeaningValue Depth(IEngineTarget target, ApiMethod based, MeaningValue position)
    {
        var first = target.Call(based, [])
                    ?? throw new EmissionException("The index of the first depth is an integer and its routine returned none.");

        return target.Compute(MeaningEffect.Subtract, Word, [first, position]);
    }

    private static void WriteReads(
        IEngineTarget target,
        ApiMethod reads,
        ApiMethod held,
        ApiMethod based,
        ApiMethod addresses,
        ApiState stack,
        TemporaryCoats coats,
        PortDivision division,
        int port,
        ApiState? cells)
    {
        var received = target.Begin(reads);
        var (lifetime, position) = received;
        var elsewhere = StorePorts.WriteCellsBranch(target, held, received, division, port);
        target.Return(coats.Read(target, stack, Depth(target, based, position)));

        if (elsewhere is not null)
        {
            target.Mark(elsewhere);
            var address = target.Call(addresses, [lifetime, position])
                          ?? throw new EmissionException(
                              "The address of a location is an integer and this routine returned none.");

            target.Return(target.Read(CellArrays.Reached(cells), address));
        }

        target.End();
    }

    private static void WriteWrites(
        IEngineTarget target,
        ApiMethod writes,
        ApiMethod held,
        ApiMethod based,
        ApiMethod addresses,
        ApiState stack,
        TemporaryCoats coats,
        PortDivision division,
        int port,
        ApiState? cells)
    {
        var received = target.Begin(writes);
        var (lifetime, position, word) = received;
        var elsewhere = StorePorts.WriteCellsBranch(target, held, received, division, port);
        coats.Write(target, stack, word, Depth(target, based, position));
        target.Return(null);

        if (elsewhere is not null)
        {
            target.Mark(elsewhere);
            var address = target.Call(addresses, [lifetime, position])
                          ?? throw new EmissionException(
                              "The address of a location is an integer and this routine returned none.");

            target.Write(CellArrays.Reached(cells), word, address);
            target.Return(null);
        }

        target.End();
    }
}
