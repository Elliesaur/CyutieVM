using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms.Routines;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Providers.Masking;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Providers.Control;

internal sealed partial class HostLocalJumpProvider
{
    public void EmitReader(IEngineTarget target, EngineBuild build, FormParameters parameters)
    {
        build.Publish(
            Requirement.Control,
            Write(
                target,
                build,
                ControlKeys.Reading(build),
                MaskingSites.Derivation(build),
                Redirections.Roles(build),
                parameters));
    }

    private EngineApi Write(
        IEngineTarget target,
        EngineBuild? build,
        ControlKeys keys,
        ApiMethod derives,
        ApiState roles,
        FormParameters parameters)
    {
        var threaded = DerivedKeys.Joined(target, build, () => Positioned(target));
        var keyed = DerivedKeys.For(build, threaded, derives, keys);

        var position = threaded.EntriesFor(Redirections.ThreadedPosition);
        var spelling = build is null ? 0UL : build.WordFor(EncodingPurpose);
        var opens = target.DeclareRoutine(OpensRoutine, Word, [Word]);
        var folds = target.DeclareRoutine(FoldsRoutine, Word, [Word, Word]);
        var family = Redirections.Declared(target);

        WriteOpening(target, opens, keyed, keys);
        WriteOffset(target, folds, keyed, keys, spelling);
        WriteStartRoutine(target, family[RedirectionRoutines.Start], opens, position);
        WriteRedirectionRoutine(target, family[RedirectionRoutines.GoTo], folds, position);
        WriteConditionalRoutine(target, family[RedirectionRoutines.GoToWhen], folds, position, roles, parameters);

        var seam = EngineApi.Empty.Exposing(Redirections.Redirectable, family);

        return build is null
            ? seam.Exposing(Redirections.ThreadedPosition, position)
            : seam;
    }

    private static EngineApi Positioned(IEngineTarget target)
    {
        var here = target.DeclareState(HereLocation, Word);
        var family = Redirections.DeclaredPosition(target);
        WriteWhereControlIs(target, family[PositionRoutines.Current], here);
        WriteLandingRoutine(target, family[PositionRoutines.Land], here);

        return EngineApi.Empty.Exposing(Redirections.ThreadedPosition, family);
    }

    private static void WriteOpening(
        IEngineTarget target, ApiMethod opens, DerivedKeys derives, ControlKeys keys)
    {
        var named = target.Begin(opens)[0];
        var key = Redirections.Derived(target, derives, keys);
        var unkeyed = target.Compute(MeaningEffect.Xor, Word, [named, key]);

        target.Return(target.Compute(MeaningEffect.Subtract, Word, [unkeyed, keys.Cut(target, key, EntryOrigin)]));
        target.End();
    }

    private static void WriteOffset(
        IEngineTarget target, ApiMethod folds, DerivedKeys derives, ControlKeys keys, ulong spelling)
    {
        var (stored, site) = target.Begin(folds);
        var key = Redirections.Derived(target, derives, keys);
        var stride = WordMasks.Either(
            target, keys.Cut(target, key, ArrivalStride), target.Constant(Word, 1));

        var stepped = target.Compute(MeaningEffect.Multiply, Word, [site, stride]);
        var keyed = target.Compute(MeaningEffect.Xor, Word, [stepped, key]);
        var unfolded = SlotEncoding.Xored(target, stored, keyed, spelling);

        target.Return(
            target.Compute(MeaningEffect.Subtract, Word, [unfolded, keys.Cut(target, key, ArrivalFold)]));

        target.End();
    }

    private static void WriteWhereControlIs(IEngineTarget target, ApiMethod at, ApiState here)
    {
        target.Begin(at);
        target.Return(target.Read(here));
        target.End();
    }

    private static void WriteLandingRoutine(IEngineTarget target, ApiMethod lands, ApiState here)
    {
        target.Write(here, target.Begin(lands)[0]);
        target.Return(null);
        target.End();
    }

    private static void WriteStartRoutine(
        IEngineTarget target, ApiMethod starts, ApiMethod opens, IReadOnlyList<ApiMethod> position)
    {
        var named = target.Begin(starts)[0];
        target.Call(
            position[PositionRoutines.Land],
            [
                target.Call(opens, [named])
                ?? throw new EmissionException("A position is an integer and this routine returned none.")
            ]);

        target.Return(null);
        target.End();
    }

    private static void WriteRedirectionRoutine(
        IEngineTarget target, ApiMethod goes, ApiMethod folds, IReadOnlyList<ApiMethod> position)
    {
        var named = target.Begin(goes)[0];
        target.Call(position[PositionRoutines.Land], [Position(target, folds, position, named)]);
        target.Return(null);
        target.End();
    }

    private static void WriteConditionalRoutine(
        IEngineTarget target,
        ApiMethod goesWhen,
        ApiMethod folds,
        IReadOnlyList<ApiMethod> position,
        ApiState roles,
        FormParameters parameters)
    {
        var (condition, destination) = target.Begin(goesWhen);
        var at = target.Constant(Word, parameters.Number(FlagsRole));
        var bit = target.Constant(Word, 1L << (int)parameters.Number(Redirections.ConditionBit));
        target.Write(
            roles,
            WordMasks.Either(
                target,
                WordMasks.Both(target, target.Read(roles, at), WordMasks.Not(target, bit)),
                Redirections.WriteBitMask(target, condition, parameters)),
            at);

        var past = target.Label();
        target.GoToWhen(WordMasks.Both(target, target.Read(roles, at), bit), false, past);
        target.Call(position[PositionRoutines.Land], [Position(target, folds, position, destination)]);
        target.Return(null);
        target.Mark(past);
        target.Return(null);
        target.End();
    }

    private static MeaningValue Position(
        IEngineTarget target, ApiMethod folds, IReadOnlyList<ApiMethod> position, MeaningValue named)
    {
        return target.Call(
                   folds,
                   [
                       named,
                       target.Call(position[PositionRoutines.Current], [])
                       ?? throw new EmissionException(
                           "The position control is at is an integer and this routine returned none.")
                   ])
               ?? throw new EmissionException("A position is an integer and this routine returned none.");
    }
}
