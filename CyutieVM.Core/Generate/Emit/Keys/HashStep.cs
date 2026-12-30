namespace CyutieVM.Core.Generate.Emit.Keys;

/// <summary>Names one step of a hash. None of them maps two values to one.</summary>
internal enum HashStep
{
    Multiply,
    FoldRight,
    FoldLeft,
    Rotate,
    Swap,
    Add,
    Mask,
    Invert
}
