using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms.Routines;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Providers.Readiness;

internal sealed partial class BlockChainedRegionsProvider
{
    public void EmitReader(IEngineTarget target, EngineBuild build, FormParameters parameters)
    {
        build.Publish(Requirement.Readiness, Write(target, Stagings.Derived(build), parameters));
    }

    private EngineApi Write(IEngineTarget target, ApiMethod derives, FormParameters parameters)
    {
        var anchored = target.DeclareState(Anchored, Word);
        var chained = target.DeclareState(Chained, Word);
        var resets = target.DeclareExtent(ResetRun, Word, Staged(parameters));
        var staged = target.DeclareExtent(StagedRun, Word, Staged(parameters));

        var cipher = Stagings.Cipher(target);
        var derivation = Stagings.Derivation(target);

        var opens = target.DeclareRoutine(OpensRoutine, Word, []);
        var anchors = target.DeclareRoutine(AnchorsRoutine, Word, [Word]);
        var advance = target.DeclareRoutine(AdvanceRoutine, Word, [Word]);
        var family = Stagings.Declared(target);

        WriteOpening(target, opens, derives, anchored, parameters);
        WriteAnchor(target, anchors, anchored, parameters);
        WriteStep(target, advance, parameters);
        WriteStaging(
            target, family[ReadinessRoutines.Prepare], anchors, advance, cipher, chained, resets, staged, parameters);
        WriteWhatIsUsable(target, family[ReadinessRoutines.IsReady], staged);
        WriteBinding(target, family[ReadinessRoutines.Bind], derivation, resets);

        return EngineApi.Empty.Exposing(Stagings.StagesRegions, family);
    }

    private static void WriteOpening(
        IEngineTarget target,
        ApiMethod opens,
        ApiMethod derives,
        ApiState anchored,
        FormParameters parameters)
    {
        target.Begin(opens);
        var word = target.Call(
            derives,
            [
                target.Constant(Word, parameters.Number(Stagings.DerivationDomain)),
                target.Constant(Word, parameters.Number(Stagings.DerivationOrdinal))
            ]) ?? throw new EmissionException("A derivation returns an integer and this one returned none.");

        target.Write(anchored, word);
        target.Return(word);
        target.End();
    }

    private static void WriteAnchor(
        IEngineTarget target, ApiMethod anchors, ApiState anchored, FormParameters parameters)
    {
        var region = target.Begin(anchors)[0];
        var carried = WordMasks.Sum(
            target,
            target.Read(anchored),
            target.Compute(
                MeaningEffect.Multiply,
                Word,
                [region, target.Constant(Word, parameters.Number(ChainStep))]));

        target.Return(Odd(target, Stagings.WriteRotateLeft(target, carried, parameters.Number(AnchorRotation))));
        target.End();
    }

    private static void WriteStep(IEngineTarget target, ApiMethod advance, FormParameters parameters)
    {
        var previous = target.Begin(advance)[0];
        var carried = target.Compute(
            MeaningEffect.Multiply,
            Word,
            [previous, target.Constant(Word, parameters.Number(ChainStep))]);

        target.Return(Odd(target, Stagings.WriteRotateLeft(target, carried, parameters.Number(ChainRotation))));
        target.End();
    }

    private static void WriteStaging(
        IEngineTarget target,
        ApiMethod stages,
        ApiMethod anchors,
        ApiMethod advance,
        ApiMethod cipher,
        ApiState chained,
        ApiState resets,
        ApiState staged,
        FormParameters parameters)
    {
        var (region, bytes) = target.Begin(stages);
        var elsewhere = target.Label();
        target.GoToWhen(
            WordMasks.AnyBitSet(target, target.Read(staged, region)), true, elsewhere);

        var chains = WordMasks.AnyBitSet(
            target,
            WordMasks.Both(
                target, region, target.Constant(Word, parameters.Number(ResetsEvery) - 1)));

        var every = WordMasks.Not(target, chains);
        var before = WordMasks.Both(
            target,
            target.Compute(MeaningEffect.Subtract, Word, [region, target.Constant(Word, 1)]),
            chains);

        target.GoToWhen(
            WordMasks.Either(
                target,
                every,
                WordMasks.AnyBitSet(target, target.Read(staged, before))),
            false,
            elsewhere);

        var held = target.Read(resets, region);
        var bound = WordMasks.AnyBitSet(target, held);
        var anchor = target.Call(anchors, [region])
                     ?? throw new EmissionException("An anchor returns a key and this one returned none.");

        var reset = WordMasks.Either(
            target,
            WordMasks.Both(target, held, bound),
            WordMasks.Both(target, anchor, WordMasks.Not(target, bound)));

        var next = target.Call(advance, [target.Read(chained)])
                   ?? throw new EmissionException("A step returns a key and this one returned none.");

        var key = WordMasks.Either(
            target,
            WordMasks.Both(target, reset, every),
            WordMasks.Both(target, next, chains));

        target.Write(chained, key);
        target.Call(cipher, [bytes, key]);
        target.Write(staged, target.Constant(Word, -1), region);
        target.Return(target.Constant(Word, -1));

        target.Mark(elsewhere);
        target.Return(target.Constant(Word, 0));
        target.End();
    }

    private static void WriteWhatIsUsable(IEngineTarget target, ApiMethod usable, ApiState staged)
    {
        var region = target.Begin(usable)[0];
        target.Return(WordMasks.AnyBitSet(target, target.Read(staged, region)));
        target.End();
    }

    private static void WriteBinding(
        IEngineTarget target, ApiMethod binds, ApiMethod derivation, ApiState resets)
    {
        var (text, region) = target.Begin(binds);
        var derived = target.Call(derivation, [text, region])
                      ?? throw new EmissionException(
                          "A derived key is an integer and this host call returned none.");

        target.Write(resets, Odd(target, derived), region);
        target.Return(target.Constant(Word, -1));
        target.End();
    }

    private static MeaningValue Odd(IEngineTarget target, MeaningValue key)
    {
        return WordMasks.Either(target, key, target.Constant(Word, 1));
    }
}
