using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Providers.Store;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Providers.Masking;

internal sealed partial class AffinePerSiteProvider
{
    public void EmitReader(IEngineTarget target, EngineBuild build, FormParameters parameters)
    {
        build.Publish(
            Requirement.Masking, MaskingSites.WriteDerivedValues(target, build, this, parameters));
    }

    public MeaningValue WriteMasking(
        IEngineTarget target,
        DerivedWords derived,
        MeaningValue classWord,
        MeaningValue position,
        MeaningValue meant,
        FormParameters parameters,
        MeaningValue? turnedBy = null)
    {
        var words = PickSet(target, derived, classWord, MaskingWords, parameters);

        return WriteRelated(
            target, classWord, position, words[0], words[1], words[2], meant, parameters, turnedBy);
    }

    public MeaningValue WriteMaskingAs(
        IEngineTarget target,
        DerivedWords derived,
        LifetimeClass lifetime,
        MeaningValue position,
        MeaningValue meant,
        FormParameters parameters,
        MeaningValue? turnedBy = null)
    {
        var words = derived.Hoisted(target, this, parameters, SetIndexes(lifetime, MaskingWords));

        return WriteRelated(
            target,
            WriteClassWord(target, lifetime),
            position,
            words[0],
            words[1],
            words[2],
            meant,
            parameters,
            turnedBy);
    }

    public MeaningValue WriteUnmaskedValue(
        IEngineTarget target,
        DerivedWords derived,
        MeaningValue classWord,
        MeaningValue position,
        MeaningValue stored,
        FormParameters parameters,
        MeaningValue? turnedBy = null)
    {
        var words = PickSet(target, derived, classWord, UnmaskedWords, parameters);

        return WriteUnrelated(
            target, classWord, position, words[0], words[1], words[2], stored, parameters, turnedBy);
    }

    public MeaningValue WriteUnmaskedValueAs(
        IEngineTarget target,
        DerivedWords derived,
        LifetimeClass lifetime,
        MeaningValue position,
        MeaningValue stored,
        FormParameters parameters,
        MeaningValue? turnedBy = null)
    {
        var words = derived.Hoisted(target, this, parameters, SetIndexes(lifetime, UnmaskedWords));

        return WriteUnrelated(
            target,
            WriteClassWord(target, lifetime),
            position,
            words[0],
            words[1],
            words[2],
            stored,
            parameters,
            turnedBy);
    }

    public IReadOnlyList<MeaningValue> WriteHoisted(
        IEngineTarget target, IReadOnlyList<MeaningValue> derived, FormParameters parameters)
    {
        if (derived.Count != Sets)
            throw new EmissionException(
                $"The Masking form '{Name}' keeps {Sets} derived values and received {derived.Count}.");

        return [.. WriteSet(target, derived[0], parameters), .. WriteSet(target, derived[1], parameters)];
    }

    private IReadOnlyList<MeaningValue> PickSet(
        IEngineTarget target,
        DerivedWords derived,
        MeaningValue classWord,
        IReadOnlyList<int> words,
        FormParameters parameters)
    {
        var read = derived.Hoisted(target, this, parameters, [.. words, .. words.Select(word => SetWords + word)]);
        Dictionary<LifetimeClass, Func<MeaningValue>> masks = [];
        foreach (var lifetime in StoredClasses.Every)
        {
            var keyed = MaskingSites.RunKeyed.Contains(lifetime);
            masks[lifetime] = () => target.Constant(Word, keyed ? -1L : 0L);
        }

        var run = MaskingSites.PerClass(target, classWord, masks, parameters);
        List<MeaningValue> chosen = [];
        for (var at = 0; at < words.Count; at++)
            chosen.Add(
                Xored(target, read[at], WordMasks.Both(target, Xored(target, read[at], read[words.Count + at]), run)));

        return chosen;
    }

    private static IReadOnlyList<MeaningValue> WriteSet(
        IEngineTarget target, MeaningValue basis, FormParameters parameters)
    {
        var offset = WriteMixed(target, basis, OffsetWhich, parameters, OffsetShift);

        var stride = WordMasks.Either(
            target,
            WriteMixed(target, basis, StrideWhich, parameters, StrideShift),
            target.Constant(Word, 1));

        var factor = WriteFactor(target, basis, parameters);

        return [offset, stride, factor, Xored(target, WriteReciprocal(target, factor), offset)];
    }

    private static MeaningValue WriteClassWord(IEngineTarget target, LifetimeClass lifetime)
    {
        return target.Constant(Word, StoredClasses.Ordinal(lifetime));
    }

    private static MeaningValue WriteRelated(
        IEngineTarget target,
        MeaningValue classWord,
        MeaningValue position,
        MeaningValue offset,
        MeaningValue stride,
        MeaningValue factor,
        MeaningValue meant,
        FormParameters parameters,
        MeaningValue? turnedBy = null)
    {
        var carried = WriteSiteTerm(target, classWord, position, offset, stride, parameters);
        var product = target.Compute(
            MeaningEffect.Multiply,
            Word,
            [MaskingSites.Mask(target, meant, WriteTranslating(target, carried), parameters, turnedBy), factor]);

        return Stepping(parameters)
            ? target.Compute(MeaningEffect.Subtract, Word, [Xored(target, product, carried), carried])
            : Xored(target, WordMasks.Sum(target, product, carried), carried);
    }

    private static MeaningValue WriteUnrelated(
        IEngineTarget target,
        MeaningValue classWord,
        MeaningValue position,
        MeaningValue offset,
        MeaningValue stride,
        MeaningValue masked,
        MeaningValue stored,
        FormParameters parameters,
        MeaningValue? turnedBy = null)
    {
        var carried = WriteSiteTerm(target, classWord, position, offset, stride, parameters);
        var product = Stepping(parameters)
            ? Xored(target, WordMasks.Sum(target, stored, carried), carried)
            : target.Compute(MeaningEffect.Subtract, Word, [Xored(target, stored, carried), carried]);

        return MaskingSites.Unmask(
            target,
            target.Compute(MeaningEffect.Multiply, Word, [product, Xored(target, masked, offset)]),
            WriteTranslating(target, carried),
            parameters,
            turnedBy);
    }

    private static MeaningValue WriteSiteTerm(
        IEngineTarget target,
        MeaningValue classWord,
        MeaningValue position,
        MeaningValue offset,
        MeaningValue stride,
        FormParameters parameters)
    {
        var site = Xored(
            target,
            target.Compute(
                MeaningEffect.ShiftLeft, Word,
                [classWord, target.Constant(Word, parameters.Number(ClassShift))]),
            position);

        return Xored(target, offset, target.Compute(MeaningEffect.Multiply, Word, [site, stride]));
    }

    private static MeaningValue WriteTranslating(IEngineTarget target, MeaningValue carried)
    {
        return WordMasks.Either(target, carried, target.Constant(Word, 1));
    }

    private static MeaningValue WriteFactor(
        IEngineTarget target, MeaningValue basis, FormParameters parameters)
    {
        return WordMasks.Either(
            target,
            WriteMixed(target, basis, FactorWhich, parameters, FactorShift),
            target.Constant(Word, 1));
    }

    private static MeaningValue WriteMixed(
        IEngineTarget target, MeaningValue basis, ulong which, FormParameters parameters, string shift)
    {
        var multiplier = WordMasks.Either(
            target,
            Xored(target, basis, target.Constant(Word, unchecked((long)(which << MixedAt)))),
            target.Constant(Word, 1));

        var mixed = WordMasks.Sum(
            target,
            basis,
            target.Compute(
                MeaningEffect.Multiply, Word, [target.Constant(Word, unchecked((long)which)), multiplier]));

        mixed = target.Compute(
            MeaningEffect.Multiply,
            Word,
            [Xored(target, mixed, Lowered(target, mixed, parameters, shift)), multiplier]);

        return Xored(
            target,
            mixed,
            target.Compute(MeaningEffect.ShiftRight, Word, [mixed, target.Constant(Word, MixedBy)]));
    }

    private static MeaningValue WriteReciprocal(IEngineTarget target, MeaningValue factor)
    {
        var undoes = factor;
        for (var doubling = 0L; doubling < Doublings; doubling++)
            undoes = target.Compute(
                MeaningEffect.Multiply, Word,
                [
                    undoes,
                    target.Compute(
                        MeaningEffect.Subtract, Word,
                        [
                            target.Constant(Word, 2),
                            target.Compute(MeaningEffect.Multiply, Word, [factor, undoes])
                        ])
                ]);

        return undoes;
    }

    private static MeaningValue Xored(IEngineTarget target, MeaningValue left, MeaningValue right)
    {
        return target.Compute(MeaningEffect.Xor, Word, [left, right]);
    }

    private static MeaningValue Lowered(
        IEngineTarget target, MeaningValue value, FormParameters parameters, string shift)
    {
        return target.Compute(
            MeaningEffect.ShiftRight, Word, [value, target.Constant(Word, parameters.Number(shift))]);
    }
}
