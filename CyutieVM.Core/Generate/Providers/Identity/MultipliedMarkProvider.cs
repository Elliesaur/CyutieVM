using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Providers.Identity;

/// <summary>Marks a host object by multiplying its number and stores a type's rotated key in an instance.</summary>
internal sealed class MultipliedMarkProvider : ProductMarkProvider
{
    public const string Name = "multiplied-mark";

    private const string KeyRotation = "key-turn";

    private const int LeastRotation = 3;

    private const int RotationSpan = 59;

    public override string Form => Name;

    protected override ulong Domain => 0x4D_55_4C_4D_41_52_4B_57UL;

    protected override string TypeDecided => "a-turned-key-the-instance-keeps";

    protected override int UndoingCost => 3;

    public override long KeyOf(int type, FormParameters parameters)
    {
        AssertType(type, parameters);
        var mixed = unchecked((ulong)type * (ulong)parameters.Number(Identities.TypeKeySpread))
                    ^ (ulong)parameters.Number(Identities.TypeKeyFirst);

        mixed ^= mixed >> 33;
        mixed = unchecked(mixed * (ulong)parameters.Number(Identities.TypeKeySecond));
        mixed ^= mixed >> 23;

        return unchecked((long)(mixed | 1UL));
    }

    /// <summary>Returns the type's key rotated toward the high bits as an instance stores it.</summary>
    public override long TagFor(int type, FormParameters parameters)
    {
        var key = unchecked((ulong)KeyOf(type, parameters));
        var turn = (int)parameters.Number(KeyRotation);

        return unchecked((long)((key << turn) | (key >> (Identities.Places - turn))));
    }

    protected override FormParameters WithTypeNumbers(
        FormParameters parameters, WordStream words, RequirementSet set)
    {
        return parameters
            .WithNumber(KeyRotation, LeastRotation + (long)(words.Next() % RotationSpan))
            .WithNumber(Identities.TypeCount, TypeCountFor(words, set))
            .WithNumber(Identities.TypeKeySpread, (long)(words.Next() | 1UL))
            .WithNumber(Identities.TypeKeyFirst, (long)(words.Next() | 1UL))
            .WithNumber(Identities.TypeKeySecond, (long)(words.Next() | 1UL));
    }

    protected override void WriteSameType(IEngineTarget target, ApiMethod same, FormParameters parameters)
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

    private static void AssertType(int type, FormParameters parameters)
    {
        if (type >= 0 && type < parameters.Number(Identities.TypeCount)) return;

        throw new EmissionException(
            $"The Identity form '{Name}' distinguishes {parameters.Number(Identities.TypeCount)} types but {type} is "
            + "not one of them.");
    }
}
