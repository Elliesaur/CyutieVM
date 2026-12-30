using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms.Routines;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Providers.Identity;

internal sealed partial class MultipliedMarkProvider
{
    public void EmitReader(IEngineTarget target, EngineBuild build, FormParameters parameters)
    {
        build.Publish(Requirement.Identity, Write(target, parameters));
    }

    private EngineApi Write(IEngineTarget target, FormParameters parameters)
    {
        var family = Identities.Declared(target);

        WriteValueOf(target, family[IdentityRoutines.Encode], parameters);
        WriteHostObjects(target, family[IdentityRoutines.Decode], parameters);
        WriteHostReference(target, family[IdentityRoutines.IsHostReference], parameters);
        WriteSameType(target, family[IdentityRoutines.HasSameType], parameters);

        return EngineApi.Empty.Exposing(Identities.DistinguishesReferences, family);
    }

    private static void WriteValueOf(IEngineTarget target, ApiMethod holds, FormParameters parameters)
    {
        var address = target.Begin(holds)[0];
        var place = parameters.Number(MarkedPlace);
        var folded = WordMasks.Both(
            target,
            target.Compute(
                MeaningEffect.Multiply,
                Word,
                [address, target.Constant(Word, parameters.Number(ReferenceFactor))]),
            target.Constant(Word, Identities.Masked(place)));

        target.Return(
            WordMasks.Both(
                target,
                WordMasks.Either(target, folded, target.Constant(Word, Marked(parameters))),
                WordMasks.AnyBitSet(target, address)));

        target.End();
    }

    private static void WriteHostObjects(IEngineTarget target, ApiMethod held, FormParameters parameters)
    {
        var reference = target.Begin(held)[0];
        var masked = target.Constant(Word, Identities.Masked(parameters.Number(MarkedPlace)));
        var product = target.Compute(
            MeaningEffect.Multiply,
            Word,
            [
                WordMasks.Both(target, reference, masked),
                target.Constant(Word, parameters.Number(ReferenceInverse))
            ]);

        target.Return(
            WordMasks.Both(
                target,
                WordMasks.Both(target, product, masked),
                WordMasks.AnyBitSet(target, reference)));

        target.End();
    }

    private static void WriteHostReference(IEngineTarget target, ApiMethod tells, FormParameters parameters)
    {
        var reference = target.Begin(tells)[0];
        target.Return(
            WordMasks.AnyBitSet(
                target,
                target.Compute(
                    MeaningEffect.ShiftRight,
                    Word,
                    [reference, target.Constant(Word, parameters.Number(Identities.FloorBits))])));

        target.End();
    }

    private static void WriteSameType(IEngineTarget target, ApiMethod same, FormParameters parameters)
    {
        var (reference, type) = target.Begin(same);
        var turn = parameters.Number(KeyRotation);
        var back = WordMasks.Either(
            target,
            target.Compute(MeaningEffect.ShiftRight, Word, [reference, target.Constant(Word, turn)]),
            target.Compute(
                MeaningEffect.ShiftLeft, Word, [reference, target.Constant(Word, Identities.Places - turn)]));

        target.Return(WordMasks.Same(target, back, type));
        target.End();
    }

    private static long Marked(FormParameters parameters)
    {
        return 1L << (int)parameters.Number(MarkedPlace);
    }
}
