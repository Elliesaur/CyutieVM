using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms.Routines;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Providers.Masking;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Providers.Control;

internal sealed partial class StoreTableJumpProvider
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
        if (keys.Keyed) return WriteKeyed(target, build, threaded, keys, roles, parameters);

        var keyed = DerivedKeys.For(build, threaded, derives, keys);

        var spelling = build is null ? 0UL : build.WordFor(EncodingPurpose);
        var targets = target.DeclareExtent(TargetRun, Word, (int)Width(parameters));
        var writes = target.DeclareRoutine(TargetRoutine, Word, [Word]);
        var fills = target.DeclareRoutine(FillsRoutine, null, []);
        var folds = target.DeclareRoutine(FoldsRoutine, Word, [Word, Word]);
        var family = Redirections.Declared(target);

        WriteTarget(target, writes, keys, parameters);
        WriteTable(target, fills, writes, targets, roles, parameters);
        WriteFold(target, folds, keyed, keys, parameters, spelling);
        WriteStartRoutine(target, family[RedirectionRoutines.Start], fills, folds, targets, roles, parameters);
        WriteRedirectionRoutine(target, family[RedirectionRoutines.GoTo], folds, targets, roles, parameters);
        WriteConditionalRoutine(target, family[RedirectionRoutines.GoToWhen], folds, targets, roles, parameters);

        var seam = EngineApi.Empty.Exposing(Redirections.Redirectable, family);

        return build is null
            ? seam.Exposing(
                Redirections.ThreadedPosition, threaded.EntriesFor(Redirections.ThreadedPosition))
            : seam;
    }

    private static EngineApi WriteKeyed(
        IEngineTarget target,
        EngineBuild? build,
        EngineApi threaded,
        ControlKeys keys,
        ApiState roles,
        FormParameters parameters)
    {
        var spelling = build is null ? 0UL : build.WordFor(EncodingPurpose);
        var family = Redirections.Declared(target);
        WriteKeyedStart(target, family[RedirectionRoutines.Start], keys, roles, parameters, spelling);
        WriteKeyedRedirection(target, family[RedirectionRoutines.GoTo], keys, roles, parameters, spelling);
        WriteKeyedConditional(target, family[RedirectionRoutines.GoToWhen], keys, roles, parameters, spelling);

        var seam = EngineApi.Empty.Exposing(Redirections.Redirectable, family);

        return build is null
            ? seam.Exposing(Redirections.ThreadedPosition, threaded.EntriesFor(Redirections.ThreadedPosition))
            : seam;
    }

    private static void WriteKeyedStart(
        IEngineTarget target,
        ApiMethod starts,
        ControlKeys keys,
        ApiState roles,
        FormParameters parameters,
        ulong spelling)
    {
        var named = target.Begin(starts)[0];
        target.Write(
            roles,
            Recovered(target, named, keys, parameters, spelling),
            target.Constant(Word, parameters.Number(NextRole)));

        target.Return(null);
        target.End();
    }

    private static void WriteKeyedRedirection(
        IEngineTarget target,
        ApiMethod goes,
        ControlKeys keys,
        ApiState roles,
        FormParameters parameters,
        ulong spelling)
    {
        var named = target.Begin(goes)[0];
        target.Write(
            roles,
            Recovered(target, named, keys, parameters, spelling),
            target.Constant(Word, parameters.Number(NextRole)));

        target.Return(null);
        target.End();
    }

    private static void WriteKeyedConditional(
        IEngineTarget target,
        ApiMethod goesWhen,
        ControlKeys keys,
        ApiState roles,
        FormParameters parameters,
        ulong spelling)
    {
        var (condition, destination) = target.Begin(goesWhen);
        var past = target.Label();
        target.GoToWhen(Redirections.WriteBitMask(target, condition, parameters), false, past);
        target.Write(
            roles,
            Recovered(target, destination, keys, parameters, spelling),
            target.Constant(Word, parameters.Number(NextRole)));

        target.Return(null);
        target.Mark(past);
        target.Return(null);
        target.End();
    }

    private static MeaningValue Recovered(
        IEngineTarget target, MeaningValue named, ControlKeys keys, FormParameters parameters, ulong spelling)
    {
        var key = keys.Read(target);
        var mask = target.Constant(Word, unchecked((long)(Width(parameters) - 1UL)));
        var stride = WordMasks.Either(
            target,
            WordMasks.Both(
                target,
                target.Compute(MeaningEffect.ShiftRight, Word, [key, target.Constant(Word, StrideShift)]),
                mask),
            target.Constant(Word, 1));

        var origin = WordMasks.Both(
            target,
            target.Compute(
                MeaningEffect.Xor,
                Word,
                [
                    target.Compute(MeaningEffect.ShiftRight, Word, [key, target.Constant(Word, OriginShift)]),
                    target.Constant(Word, unchecked((long)Mixed(keys, parameters)))
                ]),
            mask);

        var entry = WordMasks.Both(
            target,
            WordMasks.Sum(
                target,
                target.Compute(MeaningEffect.Multiply, Word, [WordMasks.Both(target, named, mask), stride]),
                origin),
            mask);

        var bits = target.Constant(Word, parameters.Number(TableBits));
        var folded = target.Compute(
            MeaningEffect.Xor,
            Word,
            [target.Constant(Word, unchecked((long)Fold(keys, parameters))), key]);

        var unfolded = SlotEncoding.Xored(
            target, target.Compute(MeaningEffect.ShiftRight, Word, [named, bits]), folded, spelling);

        return WordMasks.Either(target, target.Compute(MeaningEffect.ShiftLeft, Word, [unfolded, bits]), entry);
    }

    private static EngineApi Positioned(
        IEngineTarget target, ApiState roles, FormParameters parameters)
    {
        var family = Redirections.DeclaredPosition(target);
        WriteWhereControlIs(target, family[PositionRoutines.Current], roles, parameters);
        WriteLandingRoutine(target, family[PositionRoutines.Land], roles, parameters);

        return EngineApi.Empty.Exposing(Redirections.ThreadedPosition, family);
    }

    private static void WriteTarget(
        IEngineTarget target, ApiMethod writes, ControlKeys keys, FormParameters parameters)
    {
        var position = target.Begin(writes)[0];
        var stepped = target.Compute(
            MeaningEffect.Multiply,
            Word,
            [position, target.Constant(Word, unchecked((long)Stride(keys, parameters)))]);

        var moved = WordMasks.Sum(
            target, stepped, target.Constant(Word, unchecked((long)Origin(keys, parameters))));

        target.Return(
            WordMasks.Both(target, moved, target.Constant(Word, unchecked((long)(Width(parameters) - 1UL)))));

        target.End();
    }

    private static void WriteTable(
        IEngineTarget target,
        ApiMethod fills,
        ApiMethod writes,
        ApiState targets,
        ApiState roles,
        FormParameters parameters)
    {
        target.Begin(fills);
        var work = target.Constant(Word, parameters.Number(WorkRole));
        target.Write(roles, target.Constant(Word, 0), work);

        var again = target.Label();
        target.Mark(again);
        var position = target.Read(roles, work);
        target.Write(
            targets,
            target.Call(writes, [position])
            ?? throw new EmissionException("A target is an integer and this routine returned none."),
            position);

        var following = WordMasks.Sum(target, position, target.Constant(Word, 1));
        target.Write(roles, following, work);
        target.GoToWhen(
            WordMasks.AtMost(
                target, following, target.Constant(Word, unchecked((long)(Width(parameters) - 1UL)))),
            true,
            again);

        target.Return(null);
        target.End();
    }

    private static void WriteFold(
        IEngineTarget target,
        ApiMethod folds,
        DerivedKeys derives,
        ControlKeys keys,
        FormParameters parameters,
        ulong spelling)
    {
        var (stored, site) = target.Begin(folds);
        var bits = target.Constant(Word, parameters.Number(TableBits));
        var high = target.Compute(MeaningEffect.ShiftRight, Word, [stored, bits]);
        var keyed = target.Compute(
            MeaningEffect.Xor,
            Word,
            [
                target.Constant(Word, unchecked((long)Fold(keys, parameters))),
                Redirections.Derived(target, derives, keys)
            ]);

        var unfolded = SlotEncoding.Xored(target, high, keyed, spelling);

        target.Return(
            WordMasks.Either(
                target,
                target.Compute(MeaningEffect.ShiftLeft, Word, [unfolded, bits]),
                site));

        target.End();
    }

    private static void WriteWhereControlIs(
        IEngineTarget target, ApiMethod at, ApiState roles, FormParameters parameters)
    {
        target.Begin(at);
        target.Return(target.Read(roles, target.Constant(Word, parameters.Number(NextRole))));
        target.End();
    }

    private static void WriteLandingRoutine(
        IEngineTarget target, ApiMethod lands, ApiState roles, FormParameters parameters)
    {
        var position = target.Begin(lands)[0];
        target.Write(roles, position, target.Constant(Word, parameters.Number(NextRole)));
        target.Return(null);
        target.End();
    }

    private static void WriteStartRoutine(
        IEngineTarget target,
        ApiMethod starts,
        ApiMethod fills,
        ApiMethod folds,
        ApiState targets,
        ApiState roles,
        FormParameters parameters)
    {
        var named = target.Begin(starts)[0];
        target.Call(fills, []);
        target.Write(
            roles, Position(target, folds, targets, named, parameters),
            target.Constant(Word, parameters.Number(NextRole)));

        target.Return(null);
        target.End();
    }

    private static void WriteRedirectionRoutine(
        IEngineTarget target,
        ApiMethod goes,
        ApiMethod folds,
        ApiState targets,
        ApiState roles,
        FormParameters parameters)
    {
        var named = target.Begin(goes)[0];
        target.Write(
            roles, Position(target, folds, targets, named, parameters),
            target.Constant(Word, parameters.Number(NextRole)));

        target.Return(null);
        target.End();
    }

    private static void WriteConditionalRoutine(
        IEngineTarget target,
        ApiMethod goesWhen,
        ApiMethod folds,
        ApiState targets,
        ApiState roles,
        FormParameters parameters)
    {
        var (condition, destination) = target.Begin(goesWhen);
        var past = target.Label();
        target.GoToWhen(Redirections.WriteBitMask(target, condition, parameters), false, past);
        target.Write(
            roles, Position(target, folds, targets, destination, parameters),
            target.Constant(Word, parameters.Number(NextRole)));

        target.Return(null);
        target.Mark(past);
        target.Return(null);
        target.End();
    }

    private static MeaningValue Position(
        IEngineTarget target,
        ApiMethod folds,
        ApiState targets,
        MeaningValue named,
        FormParameters parameters)
    {
        var entry = target.Read(
            targets,
            WordMasks.Both(
                target, named, target.Constant(Word, unchecked((long)(Width(parameters) - 1UL)))));

        return target.Call(folds, [named, entry])
               ?? throw new EmissionException("A position is an integer and this routine returned none.");
    }
}
