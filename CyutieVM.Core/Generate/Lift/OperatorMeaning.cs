using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Generate.Lift;

internal sealed record OperatorMeaning
{
    public required OperatorShape Shape { get; init; }

    public MeaningEffect? Effect { get; init; }

    public MeaningEffect? Checks { get; init; }

    public bool ReadsSigned { get; init; }

    public static OperatorMeaning Directly(MeaningEffect effect, bool readsSigned = false)
    {
        return new OperatorMeaning { Shape = OperatorShape.Direct, Effect = effect, ReadsSigned = readsSigned };
    }

    public static OperatorMeaning Faulting(MeaningEffect effect)
    {
        return new OperatorMeaning { Shape = OperatorShape.Checked, Effect = effect };
    }

    public static OperatorMeaning Dividing(MeaningEffect effect, bool readsSigned)
    {
        return new OperatorMeaning
        {
            Shape = OperatorShape.Divided, Checks = MeaningEffect.Compare, Effect = effect, ReadsSigned = readsSigned
        };
    }

    public static OperatorMeaning Overflowing(MeaningEffect effect)
    {
        return new OperatorMeaning { Shape = OperatorShape.Overflows, Effect = effect, ReadsSigned = true };
    }

    public static OperatorMeaning Guarding(MeaningEffect checks)
    {
        return new OperatorMeaning
        {
            Shape = OperatorShape.Guarded, Checks = checks, Effect = MeaningEffect.Raise
        };
    }

    public static OperatorMeaning Raising()
    {
        return new OperatorMeaning { Shape = OperatorShape.Raises, Effect = MeaningEffect.Raise };
    }

    public static OperatorMeaning Shaped(OperatorShape shape)
    {
        return new OperatorMeaning { Shape = shape };
    }
}
