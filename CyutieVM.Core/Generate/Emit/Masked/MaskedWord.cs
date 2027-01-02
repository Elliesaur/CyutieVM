using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Generate.Emit.Masked;

/// <summary>A value as two words and their code. A value that is no secret has no mask and no code.</summary>
internal readonly record struct MaskedWord(MeaningValue Masked, MeaningValue? Mask, ValueCode Code = default)
{
    /// <summary>Returns a value that is no secret.</summary>
    public static MaskedWord Plain(MeaningValue value)
    {
        return new MaskedWord(value, null);
    }
}
