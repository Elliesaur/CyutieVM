using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms.Routines;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Providers.Readiness;

internal sealed partial class TreeChainedRegionsProvider
{
    public void EmitReader(IEngineTarget target, EngineBuild build, FormParameters parameters)
    {
        build.Publish(Requirement.Readiness, Write(target, Stagings.Derived(build), parameters));
    }

    private EngineApi Write(IEngineTarget target, ApiMethod derives, FormParameters parameters)
    {
        var anchored = target.DeclareState(Anchored, Word);
        var keys = target.DeclareExtent(KeyRun, Word, Staged(parameters));
        var bound = target.DeclareExtent(BoundRun, Word, Staged(parameters));

        var cipher = Stagings.Cipher(target);
        var derivation = Stagings.Derivation(target);

        var opens = target.DeclareRoutine(OpensRoutine, Word, []);
        var anchors = target.DeclareRoutine(AnchorsRoutine, Word, []);
        var steps = target.DeclareRoutine(StepsRoutine, Word, [Word, Word]);
        var family = Stagings.Declared(target);

        WriteOpening(target, opens, derives, anchored, parameters);
        WriteAnchor(target, anchors, anchored, parameters);
        WriteStep(target, steps, parameters);
        WriteStaging(target, family[ReadinessRoutines.Prepare], anchors, steps, cipher, keys, bound);
        WriteWhatIsUsable(target, family[ReadinessRoutines.IsReady], keys);
        WriteBinding(target, family[ReadinessRoutines.Bind], derivation, bound);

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
        target.Begin(anchors);
        target.Return(Odd(target, Stagings.WriteRotateLeft(target, target.Read(anchored), parameters.Number(AnchorRotation))));
        target.End();
    }

    private static void WriteStep(IEngineTarget target, ApiMethod steps, FormParameters parameters)
    {
        var (parent, sibling) = target.Begin(steps);
        var carried = WordMasks.Sum(
            target,
            target.Compute(
                MeaningEffect.Multiply, Word, [parent, target.Constant(Word, parameters.Number(ChainStep))]),
            target.Compute(
                MeaningEffect.Multiply,
                Word,
                [sibling, target.Constant(Word, parameters.Number(SiblingStep))]));

        target.Return(Odd(target, Stagings.WriteRotateLeft(target, carried, parameters.Number(ChainRotation))));
        target.End();
    }

    private static void WriteStaging(
        IEngineTarget target,
        ApiMethod stages,
        ApiMethod anchors,
        ApiMethod steps,
        ApiMethod cipher,
        ApiState keys,
        ApiState bound)
    {
        var (region, bytes) = target.Begin(stages);
        var part = region;
        var elsewhere = target.Label();
        target.GoToWhen(WordMasks.AnyBitSet(target, target.Read(keys, part)), true, elsewhere);

        var root = WordMasks.Not(target, WordMasks.AnyBitSet(target, part));
        var parent = WordMasks.Both(
            target,
            target.Compute(
                MeaningEffect.ShiftRight,
                Word,
                [
                    target.Compute(MeaningEffect.Subtract, Word, [part, target.Constant(Word, 1)]),
                    target.Constant(Stagings.Count, 1)
                ]),
            WordMasks.Not(target, root));

        var above = target.Read(keys, parent);
        var held = target.Read(bound, part);
        var given = WordMasks.AnyBitSet(target, held);
        target.GoToWhen(
            WordMasks.Either(target, WordMasks.Either(target, given, root), WordMasks.AnyBitSet(target, above)),
            false,
            elsewhere);

        var anchor = target.Call(anchors, [])
                     ?? throw new EmissionException("An anchor returns a key and this one returned none.");

        var stepped = target.Call(steps, [above, part])
                      ?? throw new EmissionException("A step returns a key and this one returned none.");

        var unbound = WordMasks.Either(
            target,
            WordMasks.Both(target, anchor, root),
            WordMasks.Both(target, stepped, WordMasks.Not(target, root)));

        var key = WordMasks.Either(
            target,
            WordMasks.Both(target, held, given),
            WordMasks.Both(target, unbound, WordMasks.Not(target, given)));

        target.Write(keys, key, part);
        target.Call(cipher, [bytes, key]);
        target.Return(target.Constant(Word, -1));

        target.Mark(elsewhere);
        target.Return(target.Constant(Word, 0));
        target.End();
    }

    private static void WriteWhatIsUsable(IEngineTarget target, ApiMethod usable, ApiState keys)
    {
        var region = target.Begin(usable)[0];
        target.Return(WordMasks.AnyBitSet(target, target.Read(keys, region)));
        target.End();
    }

    private static void WriteBinding(
        IEngineTarget target, ApiMethod binds, ApiMethod derivation, ApiState bound)
    {
        var (text, region) = target.Begin(binds);
        var derived = target.Call(derivation, [text, region])
                      ?? throw new EmissionException(
                          "A derived key is an integer and this host call returned none.");

        target.Write(bound, Odd(target, derived), region);
        target.Return(target.Constant(Word, -1));
        target.End();
    }

    private static MeaningValue Odd(IEngineTarget target, MeaningValue key)
    {
        return WordMasks.Either(target, key, target.Constant(Word, 1));
    }
}
