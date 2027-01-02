using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Providers.Masking;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Providers.Store;

internal sealed partial class RegisterFileAndCellsProvider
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
        List<ApiState> banks = [];
        for (var port = 0; port < reading.Count; port++)
            banks.Add(target.DeclareExtent(
                $"{FileRun}{port}", Word, (int)(reading.To(port) - reading.From(port))));

        var coats = TemporaryCoats.Over(target, build, banks);
        var cells = CellArrays.Declared(target, parameters);
        var roles = target.DeclareExtent(RoleRun, Word, (int)parameters.Number(RoleLocations));
        var held = target.DeclareRoutine(InFileRoutine, Word, [Word, Word]);
        var reads = target.DeclareRoutine(ReadsRoutine, Word, [Word, Word]);
        var constants = target.DeclareRoutine(ConstantsRoutine, Word, [Word]);
        var writes = target.DeclareRoutine(WritesRoutine, null, [Word, Word, Word]);
        var hosted = HostLocations.Declare(target);
        List<ApiMethod> readPorts = [];
        List<ApiMethod> writePorts = [];
        for (var port = 0; port < reading.Count; port++)
            readPorts.Add(target.DeclareRoutine($"{ReadsRoutine}{port}", Word, [Word, Word]));

        for (var port = 0; port < writing.Count; port++)
            writePorts.Add(target.DeclareRoutine($"{WritesRoutine}{port}", null, [Word, Word, Word]));

        WriteFileContents(target, held, parameters);
        StorePorts.WriteRouter(target, reads, held, readPorts, reading);
        StorePorts.WriteRouter(target, writes, held, writePorts, writing);
        for (var port = 0; port < reading.Count; port++)
            WriteRegisterRead(
                target, readPorts[port], held, addresses, banks[port], coats, reading, port,
                CellArrays.Of(cells, reading, port));

        for (var port = 0; port < writing.Count; port++)
            WriteRegisterWrite(
                target, writePorts[port], held, addresses, banks[port], coats, writing, port,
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

    private static void WriteFileContents(
        IEngineTarget target, ApiMethod held, FormParameters parameters)
    {
        var (lifetime, position) = target.Begin(held);
        var temporary = WordMasks.Same(
            target, lifetime, target.Constant(Word, StoredClasses.Ordinal(LifetimeClass.Temporary)));

        var inside = WordMasks.AtMost(
            target, position, target.Constant(Word, parameters.Number(Locations) - 1));

        target.Return(WordMasks.Both(target, temporary, inside));
        target.End();
    }

    private static void WriteRegisterRead(
        IEngineTarget target,
        ApiMethod reads,
        ApiMethod held,
        ApiMethod addresses,
        ApiState bank,
        TemporaryCoats coats,
        PortDivision division,
        int port,
        ApiState? cells)
    {
        var received = target.Begin(reads);
        var (lifetime, position) = received;
        var elsewhere = StorePorts.WriteCellsBranch(target, held, received, division, port);
        target.Return(coats.Read(target, bank, BankPosition(target, position, division.From(port))));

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

    private static void WriteRegisterWrite(
        IEngineTarget target,
        ApiMethod writes,
        ApiMethod held,
        ApiMethod addresses,
        ApiState bank,
        TemporaryCoats coats,
        PortDivision division,
        int port,
        ApiState? cells)
    {
        var received = target.Begin(writes);
        var (lifetime, position, word) = received;
        var elsewhere = StorePorts.WriteCellsBranch(target, held, received, division, port);
        coats.Write(target, bank, word, BankPosition(target, position, division.From(port)));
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

    private static MeaningValue BankPosition(IEngineTarget target, MeaningValue position, long from)
    {
        return from == 0
            ? position
            : target.Compute(MeaningEffect.Subtract, Word, [position, target.Constant(Word, from)]);
    }
}
