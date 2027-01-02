using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms.Routines;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Generate.Providers.Control;

internal abstract partial class TurnedNameProvider
{
    protected override void WriteOpening(
        IEngineTarget target, ApiMethod opens, DerivedKeys derives, ControlKeys keys, ulong spelling)
    {
        var named = target.Begin(opens)[0];
        var key = Redirections.Derived(target, derives, keys);
        var entry = target.Compute(MeaningEffect.Xor, Word, [keys.Cut(target, key, EntryKey), key]);

        target.Return(SlotEncoding.Xored(target, WriteRotateRight(target, named, Rotation(keys)), entry, spelling));
        target.End();
    }

    protected override void WriteFold(
        IEngineTarget target,
        EngineBuild? build,
        ApiMethod folds,
        DerivedKeys derives,
        ControlKeys keys,
        ulong spelling)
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
}
