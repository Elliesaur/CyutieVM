using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms.Routines;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Providers.Masking;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Providers.Control;

internal sealed partial class StoreTurnedJumpProvider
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
        var threaded = DerivedKeys.Joined(target, build, () => Positioned(target, roles, parameters));
        var keyed = DerivedKeys.For(build, threaded, derives, keys);

        var spelling = build is null ? 0UL : build.WordFor(EncodingPurpose);
        var opens = target.DeclareRoutine(OpensRoutine, Word, [Word]);
        var folds = target.DeclareRoutine(FoldsRoutine, Word, [Word, Word]);
        var chooses = target.DeclareRoutine(ChoosesRoutine, Word, [Word, Word, Word]);
        var family = Redirections.Declared(target);

        WriteOpening(target, opens, keyed, keys, spelling);
        WriteFold(target, folds, keyed, keys, spelling);
        WriteChoice(target, chooses, parameters);
        WriteStartRoutine(target, family[RedirectionRoutines.Start], opens, roles, parameters);
        WriteRedirectionRoutine(target, family[RedirectionRoutines.GoTo], folds, roles, parameters);
        WriteConditionalRoutine(target, family[RedirectionRoutines.GoToWhen], folds, chooses, roles, parameters);

        var seam = EngineApi.Empty.Exposing(Redirections.Redirectable, family);

        return build is null
            ? seam.Exposing(
                Redirections.ThreadedPosition, threaded.EntriesFor(Redirections.ThreadedPosition))
            : seam;
    }

    private static EngineApi Positioned(
        IEngineTarget target, ApiState roles, FormParameters parameters)
    {
        var family = Redirections.DeclaredPosition(target);

        target.Begin(family[PositionRoutines.Current]);
        target.Return(ReadNextPosition(target, roles, parameters));
        target.End();

        var position = target.Begin(family[PositionRoutines.Land])[0];
        Hold(target, roles, position, parameters);
        target.Return(null);
        target.End();

        return EngineApi.Empty.Exposing(Redirections.ThreadedPosition, family);
    }

    private static MeaningValue WriteRotateRight(IEngineTarget target, MeaningValue word, int turn)
    {
        return WordMasks.Either(
            target,
            target.Compute(MeaningEffect.ShiftRight, Word, [word, target.Constant(Word, turn)]),
            target.Compute(
                MeaningEffect.ShiftLeft,
                Word,
                [word, target.Constant(Word, Redirections.ConditionBits - turn)]));
    }

    private static void WriteOpening(
        IEngineTarget target, ApiMethod opens, DerivedKeys derives, ControlKeys keys, ulong spelling)
    {
        var named = target.Begin(opens)[0];
        var key = Redirections.Derived(target, derives, keys);
        var entry = target.Compute(MeaningEffect.Xor, Word, [keys.Cut(target, key, EntryKey), key]);

        target.Return(SlotEncoding.Xored(target, WriteRotateRight(target, named, Rotation(keys)), entry, spelling));
        target.End();
    }

    private static void WriteFold(
        IEngineTarget target, ApiMethod folds, DerivedKeys derives, ControlKeys keys, ulong spelling)
    {
        var (stored, site) = target.Begin(folds);
        var derived = Redirections.Derived(target, derives, keys);
        var stride = WordMasks.Either(
            target, keys.Cut(target, derived, KeyStride), target.Constant(Word, 1));

        var stepped = target.Compute(MeaningEffect.Multiply, Word, [site, stride]);
        var moved = WordMasks.Sum(target, stepped, keys.Cut(target, derived, KeyOrigin));
        var key = target.Compute(MeaningEffect.Xor, Word, [moved, derived]);
        target.Return(SlotEncoding.Xored(target, WriteRotateRight(target, stored, Rotation(keys)), key, spelling));
        target.End();
    }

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
        IEngineTarget target, ApiMethod starts, ApiMethod opens, ApiState roles, FormParameters parameters)
    {
        var named = target.Begin(starts)[0];
        Hold(
            target,
            roles,
            target.Call(opens, [named])
            ?? throw new EmissionException("A position is an integer and this routine returned none."),
            parameters);

        target.Return(null);
        target.End();
    }

    private static void WriteRedirectionRoutine(
        IEngineTarget target, ApiMethod goes, ApiMethod folds, ApiState roles, FormParameters parameters)
    {
        var named = target.Begin(goes)[0];
        Hold(target, roles, Position(target, folds, named, ReadNextPosition(target, roles, parameters)), parameters);
        target.Return(null);
        target.End();
    }

    private static void WriteConditionalRoutine(
        IEngineTarget target,
        ApiMethod goesWhen,
        ApiMethod folds,
        ApiMethod chooses,
        ApiState roles,
        FormParameters parameters)
    {
        var (condition, destination) = target.Begin(goesWhen);
        var here = ReadNextPosition(target, roles, parameters);
        var there = Position(target, folds, destination, here);
        Hold(
            target,
            roles,
            target.Call(chooses, [condition, here, there])
            ?? throw new EmissionException("A position is an integer and this routine returned none."),
            parameters);

        target.Return(null);
        target.End();
    }

    private static MeaningValue Position(
        IEngineTarget target, ApiMethod folds, MeaningValue named, MeaningValue here)
    {
        return target.Call(folds, [named, here])
               ?? throw new EmissionException("A position is an integer and this routine returned none.");
    }

    private static MeaningValue ReadNextPosition(IEngineTarget target, ApiState roles, FormParameters parameters)
    {
        return target.Read(roles, target.Constant(Word, parameters.Number(NextRole)));
    }

    private static void Hold(
        IEngineTarget target, ApiState roles, MeaningValue position, FormParameters parameters)
    {
        target.Write(roles, position, target.Constant(Word, parameters.Number(NextRole)));
    }
}
