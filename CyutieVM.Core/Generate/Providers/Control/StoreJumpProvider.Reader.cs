using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms.Routines;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Providers.Masking;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Providers.Control;

internal abstract partial class StoreJumpProvider
{
    private const string OpensRoutine = "opensAtATurnedWord";
    private const string FoldsRoutine = "turnsBackAKeyedWord";
    private const string ChoosesRoutine = "keepsOnePosition";

    private const string EncodingPurpose = "spelling";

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
        var threaded = DerivedKeys.Joined(target, build, () => Positioned(target, roles, parameters));
        var keyed = DerivedKeys.For(build, threaded, derives, keys);

        var spelling = build is null ? 0UL : build.WordFor(EncodingPurpose);
        var opens = target.DeclareRoutine(OpensRoutine, Word, [Word]);
        var folds = target.DeclareRoutine(FoldsRoutine, Word, [Word, Word]);
        var chooses = target.DeclareRoutine(ChoosesRoutine, Word, [Word, Word, Word]);
        var family = Redirections.Declared(target);
        var kept = KeptAt(threaded.EntriesFor(Redirections.ThreadedPosition), roles, parameters);

        WriteOpening(target, opens, keyed, keys, spelling);
        WriteFold(target, build, folds, keyed, keys, spelling);
        WriteChoice(target, chooses, parameters);
        WriteStartRoutine(target, family[RedirectionRoutines.Start], opens, kept);
        WriteRedirectionRoutine(target, family[RedirectionRoutines.GoTo], folds, kept);
        WriteConditionalRoutine(target, family[RedirectionRoutines.GoToWhen], folds, chooses, kept);

        var seam = EngineApi.Empty.Exposing(Redirections.Redirectable, family);

        return build is null
            ? seam.Exposing(
                Redirections.ThreadedPosition, threaded.EntriesFor(Redirections.ThreadedPosition))
            : seam;
    }

    private EngineApi Positioned(
        IEngineTarget target, ApiState roles, FormParameters parameters)
    {
        var kept = DeclarePosition(target, roles, parameters);
        var family = Redirections.DeclaredPosition(target);

        target.Begin(family[PositionRoutines.Current]);
        target.Return(kept.Read(target));
        target.End();

        var position = target.Begin(family[PositionRoutines.Land])[0];
        kept.Write(target, position);
        target.Return(null);
        target.End();

        return EngineApi.Empty.Exposing(Redirections.ThreadedPosition, family);
    }

    /// <summary>Declares the place where the position is kept.</summary>
    protected virtual IKeptWord DeclarePosition(IEngineTarget target, ApiState roles, FormParameters parameters)
    {
        return new RolePosition(roles, parameters.Number(NextRole));
    }

    /// <summary>Returns how a redirection reaches that place.</summary>
    protected virtual IKeptWord KeptAt(
        IReadOnlyList<ApiMethod> position, ApiState roles, FormParameters parameters)
    {
        return new RolePosition(roles, parameters.Number(NextRole));
    }

    /// <summary>Writes the routine that reads the operation out of the name <see cref="Opened" /> returns.</summary>
    protected abstract void WriteOpening(
        IEngineTarget target, ApiMethod opens, DerivedKeys derives, ControlKeys keys, ulong spelling);

    /// <summary>Writes the routine that reads the operation out of the name <see cref="Named" /> returns.</summary>
    protected abstract void WriteFold(
        IEngineTarget target,
        EngineBuild? build,
        ApiMethod folds,
        DerivedKeys derives,
        ControlKeys keys,
        ulong spelling);

    private static void WriteChoice(IEngineTarget target, ApiMethod chooses, FormParameters parameters)
    {
        var (condition, whenTrue, whenFalse) = target.Begin(chooses);
        var mask = WordMasks.AnyBitSet(target, Redirections.WriteBitMask(target, condition, parameters));
        var apart = target.Compute(MeaningEffect.Xor, Word, [whenTrue, whenFalse]);

        target.Return(
            target.Compute(MeaningEffect.Xor, Word, [whenTrue, WordMasks.Both(target, apart, mask)]));

        target.End();
    }

    private static void WriteStartRoutine(
        IEngineTarget target, ApiMethod starts, ApiMethod opens, IKeptWord kept)
    {
        var named = target.Begin(starts)[0];
        kept.Write(
            target,
            target.Call(opens, [named])
            ?? throw new EmissionException("A position is an integer and this routine returned none."));

        target.Return(null);
        target.End();
    }

    private static void WriteRedirectionRoutine(
        IEngineTarget target, ApiMethod goes, ApiMethod folds, IKeptWord kept)
    {
        var named = target.Begin(goes)[0];
        kept.Write(target, Position(target, folds, named, kept.Read(target)));
        target.Return(null);
        target.End();
    }

    private static void WriteConditionalRoutine(
        IEngineTarget target,
        ApiMethod goesWhen,
        ApiMethod folds,
        ApiMethod chooses,
        IKeptWord kept)
    {
        var (condition, destination) = target.Begin(goesWhen);
        var here = kept.Read(target);
        var there = Position(target, folds, destination, here);
        kept.Write(
            target,
            target.Call(chooses, [condition, here, there])
            ?? throw new EmissionException("A position is an integer and this routine returned none."));

        target.Return(null);
        target.End();
    }

    private static MeaningValue Position(
        IEngineTarget target, ApiMethod folds, MeaningValue named, MeaningValue here)
    {
        return target.Call(folds, [named, here])
               ?? throw new EmissionException("A position is an integer and this routine returned none.");
    }
}
