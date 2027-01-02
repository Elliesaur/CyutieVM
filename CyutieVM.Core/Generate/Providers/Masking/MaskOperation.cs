namespace CyutieVM.Core.Generate.Providers.Masking;

/// <summary>One kind of step that a <see cref="MaskChain" /> can take back.</summary>
internal enum MaskOperation
{
    Add,
    Subtract,
    Xor,

    /// <summary>Multiplies by an odd constant.</summary>
    Multiply,

    /// <summary>Rotates to the left by a constant.</summary>
    Rotate,

    /// <summary>XORs the upper bits into the lower ones. The step undoes itself.</summary>
    Fold,

    /// <summary>XORs a mix of the lower half and a key into the upper half. The step undoes itself.</summary>
    MixUpper,

    /// <summary>XORs a mix of the upper half and a key into the lower half. The step undoes itself.</summary>
    MixLower
}
