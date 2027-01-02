using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Emit.Host;
using CyutieVM.Core.Generate.Forms.Routines;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Providers.Readiness;

internal abstract partial class SeparateKeysProvider
{
    public void EmitReader(IEngineTarget target, EngineBuild build, FormParameters parameters)
    {
        build.Publish(Requirement.Readiness, Write(target, Stagings.Derived(build), parameters));
    }

    private EngineApi Write(IEngineTarget target, ApiMethod derives, FormParameters parameters)
    {
        var keys = DeclareKeys(target, KeyRun, parameters);
        var marks = target.DeclareExtent(MarkRun, Word, Staged(parameters));

        var cipher = Stagings.Cipher(target);
        var derivation = Stagings.Derivation(target);
        var content = DeclareContent(target);

        var places = target.DeclareRoutine(PlacesRoutine, Word, [Word]);
        var keyed = target.DeclareRoutine(KeyedRoutine, Word, [Word, Word]);
        var marked = target.DeclareRoutine(MarkedRoutine, Word, [Word]);
        var family = Stagings.Declared(target);

        WritePlace(target, places, parameters);
        WriteKey(target, keyed, parameters);
        WriteWhatIsMarked(target, marked, parameters);
        WriteStaging(
            target,
            family[ReadinessRoutines.Prepare],
            places,
            keyed,
            marked,
            derives,
            cipher,
            keys,
            marks,
            content,
            parameters);
        WriteWhatIsUsable(target, family[ReadinessRoutines.IsReady], marked, marks);
        WriteBinding(target, family[ReadinessRoutines.Bind], derivation, keys);

        return EngineApi.Empty.Exposing(Stagings.StagesRegions, family);
    }

    /// <summary>Declares where the keys of the parts are kept until they are used.</summary>
    protected virtual IKeptKeys DeclareKeys(IEngineTarget target, string name, FormParameters parameters)
    {
        return new PlainKeys(target.DeclareExtent(name, Word, Staged(parameters)));
    }

    /// <summary>
    ///     Declares the location with what the part opened last says about the next key. <c>null</c> means it says
    ///     nothing.
    /// </summary>
    protected virtual ApiState? DeclareContent(IEngineTarget target)
    {
        return null;
    }

    /// <summary>Writes what <see cref="KeyBehind" /> returns.</summary>
    protected virtual MeaningValue WriteKeyBehind(
        IEngineTarget target, MeaningValue key, MeaningValue content, FormParameters parameters)
    {
        return key;
    }

    private static void WritePlace(IEngineTarget target, ApiMethod places, FormParameters parameters)
    {
        var step = target.Begin(places)[0];
        var parts = parameters.Number(Stagings.StagedParts);
        var walked = parameters.Number(WalkReversed) != 0
            ? target.Compute(
                MeaningEffect.Subtract, Word, [target.Constant(Word, parts - 1), step])
            : step;

        target.Return(
            WordMasks.Both(
                target,
                WordMasks.Sum(target, walked, target.Constant(Word, parameters.Number(WalkOrigin))),
                target.Constant(Word, parts - 1)));

        target.End();
    }

    private static void WriteKey(IEngineTarget target, ApiMethod keyed, FormParameters parameters)
    {
        var (derived, part) = target.Begin(keyed);
        var folded = target.Compute(
            MeaningEffect.Xor,
            Word,
            [
                derived,
                target.Compute(
                    MeaningEffect.Multiply,
                    Word,
                    [
                        WordMasks.Sum(target, part, target.Constant(Word, 1)),
                        target.Constant(Word, parameters.Number(KeyFold))
                    ])
            ]);

        target.Return(Odd(target, Stagings.WriteRotateLeft(target, folded, parameters.Number(KeyRotation))));
        target.End();
    }

    private static void WriteWhatIsMarked(
        IEngineTarget target, ApiMethod marked, FormParameters parameters)
    {
        var mark = target.Begin(marked)[0];
        target.Return(
            WordMasks.Same(target, mark, target.Constant(Word, parameters.Number(MarkWord))));

        target.End();
    }

    private void WriteStaging(
        IEngineTarget target,
        ApiMethod stages,
        ApiMethod places,
        ApiMethod keyed,
        ApiMethod marked,
        ApiMethod derives,
        ApiMethod cipher,
        IKeptKeys keys,
        ApiState marks,
        ApiState? content,
        FormParameters parameters)
    {
        var (region, bytes) = target.Begin(stages);
        var elsewhere = target.Label();
        var mark = target.Call(marked, [target.Read(marks, region)])
                   ?? throw new EmissionException("A mark returns an integer and this one returned none.");

        target.GoToWhen(mark, true, elsewhere);

        var held = keys.Read(target, region);
        var bound = WordMasks.AnyBitSet(target, held);
        var place = target.Call(places, [region])
                    ?? throw new EmissionException("A place returns a position and this one returned none.");

        var derived = target.Call(
            derives,
            [
                target.Constant(Word, parameters.Number(Stagings.DerivationDomain)),
                WordMasks.Sum(
                    target, place, target.Constant(Word, parameters.Number(Stagings.DerivationOrdinal)))
            ]) ?? throw new EmissionException("A derivation returns an integer and this one returned none.");

        var own = target.Call(keyed, [derived, region])
                  ?? throw new EmissionException("A key returns an integer and this one returned none.");

        var key = WordMasks.Either(
            target,
            WordMasks.Both(target, held, bound),
            WordMasks.Both(target, own, WordMasks.Not(target, bound)));

        keys.Use(target, region, key);
        if (content is null)
        {
            target.Call(cipher, [bytes, key]);
        }
        else
        {
            target.Call(cipher, [bytes, WriteKeyBehind(target, key, target.Read(content), parameters)]);
            target.Write(
                content,
                target.Call(AlgorithmPrimitives.Use(target, AlgorithmPrimitives.KeyedDigest), [bytes, region])
                ?? throw new EmissionException("A digest returns an integer and this one returned none."));
        }

        target.Write(marks, target.Constant(Word, parameters.Number(MarkWord)), region);
        target.Return(target.Constant(Word, -1));

        target.Mark(elsewhere);
        target.Return(target.Constant(Word, 0));
        target.End();
    }

    private static void WriteWhatIsUsable(
        IEngineTarget target, ApiMethod usable, ApiMethod marked, ApiState marks)
    {
        var region = target.Begin(usable)[0];
        target.Return(
            target.Call(marked, [target.Read(marks, region)])
            ?? throw new EmissionException("A mark returns an integer and this one returned none."));

        target.End();
    }

    private static void WriteBinding(
        IEngineTarget target, ApiMethod binds, ApiMethod derivation, IKeptKeys keys)
    {
        var (text, region) = target.Begin(binds);
        var derived = target.Call(derivation, [text, region])
                      ?? throw new EmissionException(
                          "A derived key is an integer and this host call returned none.");

        keys.Write(target, region, Odd(target, derived));
        target.Return(target.Constant(Word, -1));
        target.End();
    }

    private static MeaningValue Odd(IEngineTarget target, MeaningValue key)
    {
        return WordMasks.Either(target, key, target.Constant(Word, 1));
    }
}
