using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms.Routines;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Providers.Boundary;

internal abstract partial class OneEntryProvider
{
    public void EmitReader(IEngineTarget target, EngineBuild build, FormParameters parameters)
    {
        build.Publish(
            Requirement.Boundary,
            Write(target, parameters, build.Description.Set, build.WordFor(EncodingPurpose)));
    }

    private EngineApi Write(
        IEngineTarget target, FormParameters parameters, RequirementSet set, ulong spelling)
    {
        var above = target.DeclareRoutine(AboveRoutine, Word, [Word]);
        var below = target.DeclareRoutine(BelowRoutine, Word, [Word]);
        var within = target.DeclareRoutine(WithinRoutine, Word, [Word]);
        var family = Boundaries.Declared(target);
        var services = Boundaries.DeclaredServices(target, set);

        var declaring = Declaring(parameters, set)[0];
        var entry = target.DeclareHostCall(declaring.Name, declaring.Result, declaring.Parameters);

        WriteRun(target, above, parameters, spelling);
        WriteNumber(target, below, parameters, spelling);
        WriteHostObjectTest(target, within, parameters);
        WriteCarriesRoutine(target, family[HostValueRoutines.FromHost], above);
        WriteStoredRoutine(target, family[HostValueRoutines.ToHost], below);
        WriteHoldsRoutine(target, family[HostValueRoutines.IsHostObject], within);

        var requests = DeclareRequests(target, entry, parameters);
        var hostCalls = Boundaries.HostCall(set);
        for (var at = 0; at < services.Count; at++)
            WriteOneService(
                target, services[at], requests, Selecting(hostCalls[at].Named, parameters, set),
                hostCalls[at].Words);

        return EngineApi.Empty
            .Exposing(Boundaries.ConvertsValues, family)
            .Exposing(Boundaries.HostServices, services);
    }

    private static void WriteRun(
        IEngineTarget target, ApiMethod above, FormParameters parameters, ulong spelling)
    {
        var hostValue = target.Begin(above)[0];
        var bits = parameters.Number(Boundaries.StoredBits);
        var masked = WordMasks.Both(
            target,
            SlotEncoding.Xored(
                target,
                hostValue,
                target.Constant(Word, parameters.Number(Boundaries.StoredFold)),
                spelling),
            target.Constant(Word, Boundaries.Masked(bits)));

        var counted = WordMasks.Sum(
            target,
            Boundaries.WriteRotateLeft(target, masked, parameters.Number(Boundaries.StoredRotation), bits),
            target.Constant(Word, parameters.Number(StoredOrigin)));

        target.Return(
            WordMasks.Both(target, counted, WordMasks.AnyBitSet(target, hostValue)));

        target.End();
    }

    private static void WriteNumber(
        IEngineTarget target, ApiMethod below, FormParameters parameters, ulong spelling)
    {
        var kept = target.Begin(below)[0];
        var bits = parameters.Number(Boundaries.StoredBits);
        var turn = parameters.Number(Boundaries.StoredRotation);
        var counted = WordMasks.Both(
            target,
            target.Compute(
                MeaningEffect.Subtract, Word,
                [kept, target.Constant(Word, parameters.Number(StoredOrigin))]),
            target.Constant(Word, Boundaries.Masked(bits)));

        var unturned = Boundaries.WriteRotateLeft(target, counted, turn == 0 ? 0 : bits - turn, bits);

        target.Return(
            WordMasks.Both(
                target,
                SlotEncoding.Xored(
                    target,
                    unturned,
                    target.Constant(Word, parameters.Number(Boundaries.StoredFold)),
                    spelling),
                WordMasks.AnyBitSet(target, kept)));

        target.End();
    }

    private static void WriteHostObjectTest(IEngineTarget target, ApiMethod within, FormParameters parameters)
    {
        var kept = target.Begin(within)[0];
        target.Return(
            WordMasks.Not(
                target,
                WordMasks.AtMost(
                    target, kept, target.Constant(Word, parameters.Number(StoredOrigin) - 1))));

        target.End();
    }

    private static void WriteCarriesRoutine(IEngineTarget target, ApiMethod carries, ApiMethod above)
    {
        var hostValue = target.Begin(carries)[0];
        target.Return(
            target.Call(above, [hostValue])
            ?? throw new EmissionException("A stored value is an integer and the routine returned none."));

        target.End();
    }

    private static void WriteStoredRoutine(IEngineTarget target, ApiMethod carried, ApiMethod below)
    {
        var kept = target.Begin(carried)[0];
        target.Return(
            target.Call(below, [kept])
            ?? throw new EmissionException("A number is an integer and the routine returned none."));

        target.End();
    }

    private static void WriteHoldsRoutine(IEngineTarget target, ApiMethod holds, ApiMethod within)
    {
        var kept = target.Begin(holds)[0];
        target.Return(
            target.Call(within, [kept])
            ?? throw new EmissionException("A tag test returns an integer and the routine returned none."));

        target.End();
    }

    /// <summary>Declares how a request reaches the one entry.</summary>
    protected virtual IHostRequests DeclareRequests(
        IEngineTarget target, ApiMethod entry, FormParameters parameters)
    {
        return new OpenRequests(entry);
    }

    private static void WriteOneService(
        IEngineTarget target, ApiMethod service, IHostRequests requests, long selector, int words)
    {
        var received = target.Begin(service);
        for (var which = 0; which < words; which++) requests.Write(target, selector, which, received[which]);

        target.Return(requests.Write(target, selector, words, target.Constant(Word, 0)));
        target.End();
    }
}
