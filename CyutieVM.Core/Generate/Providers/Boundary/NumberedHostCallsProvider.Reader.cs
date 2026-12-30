using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms.Routines;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Providers.Boundary;

internal sealed partial class NumberedHostCallsProvider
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
        var folds = target.DeclareRoutine(FoldsRoutine, Word, [Word]);
        var unfolds = target.DeclareRoutine(UnfoldsRoutine, Word, [Word]);
        var family = Boundaries.Declared(target);
        var services = Boundaries.DeclaredServices(target, set);

        List<ApiMethod> hostCalls = [];
        foreach (var hostCall in Declaring(parameters, set))
            hostCalls.Add(
                target.DeclareHostCall(hostCall.Name, hostCall.Result, hostCall.Parameters));

        WriteFolding(target, folds, parameters, spelling);
        WriteUnfolding(target, unfolds, parameters, spelling);
        WriteCarriesRoutine(target, family[HostValueRoutines.FromHost], folds);
        WriteStoredRoutine(target, family[HostValueRoutines.ToHost], unfolds);
        WriteHostObjectTest(target, family[HostValueRoutines.IsHostObject], parameters);

        for (var at = 0; at < services.Count; at++) WriteOneService(target, services[at], hostCalls[at]);

        return EngineApi.Empty
            .Exposing(Boundaries.ConvertsValues, family)
            .Exposing(Boundaries.HostServices, services);
    }

    private static void WriteFolding(
        IEngineTarget target, ApiMethod folds, FormParameters parameters, ulong spelling)
    {
        var hostValue = target.Begin(folds)[0];
        var bits = parameters.Number(Boundaries.StoredBits);
        var masked = WordMasks.Both(
            target,
            SlotEncoding.Xored(
                target,
                hostValue,
                target.Constant(Word, parameters.Number(Boundaries.StoredFold)),
                spelling),
            target.Constant(Word, Boundaries.Masked(bits)));

        var turned = Boundaries.WriteRotateLeft(target, masked, parameters.Number(Boundaries.StoredRotation), bits);

        target.Return(
            WordMasks.Both(
                target,
                WordMasks.Either(target, turned, target.Constant(Word, Marked(parameters))),
                WordMasks.AnyBitSet(target, hostValue)));

        target.End();
    }

    private static void WriteUnfolding(
        IEngineTarget target, ApiMethod unfolds, FormParameters parameters, ulong spelling)
    {
        var kept = target.Begin(unfolds)[0];
        var bits = parameters.Number(Boundaries.StoredBits);
        var turn = parameters.Number(Boundaries.StoredRotation);
        var masked = WordMasks.Both(
            target, kept, target.Constant(Word, Boundaries.Masked(bits)));

        var unturned = Boundaries.WriteRotateLeft(target, masked, turn == 0 ? 0 : bits - turn, bits);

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

    private static void WriteCarriesRoutine(IEngineTarget target, ApiMethod carries, ApiMethod folds)
    {
        var hostValue = target.Begin(carries)[0];
        target.Return(
            target.Call(folds, [hostValue])
            ?? throw new EmissionException("A stored value is an integer and the routine returned none."));

        target.End();
    }

    private static void WriteStoredRoutine(IEngineTarget target, ApiMethod carried, ApiMethod unfolds)
    {
        var kept = target.Begin(carried)[0];
        target.Return(
            target.Call(unfolds, [kept])
            ?? throw new EmissionException("A number is an integer and the routine returned none."));

        target.End();
    }

    private static void WriteHostObjectTest(IEngineTarget target, ApiMethod holds, FormParameters parameters)
    {
        var kept = target.Begin(holds)[0];
        target.Return(
            WordMasks.AnyBitSet(
                target, WordMasks.Both(target, kept, target.Constant(Word, Marked(parameters)))));

        target.End();
    }

    private static void WriteOneService(IEngineTarget target, ApiMethod service, ApiMethod hostCall)
    {
        var received = target.Begin(service);
        target.Return(
            target.Call(hostCall, received)
            ?? throw new EmissionException("A service returns an integer and its host call returned none."));

        target.End();
    }

    private static long Marked(FormParameters parameters)
    {
        return 1L << (int)parameters.Number(MarkedPlace);
    }
}
