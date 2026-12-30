namespace CyutieVM.Core.Protection.Encoding;

/// <summary>How a call site derives the callee's path value from the caller's.</summary>
internal enum PathCombine
{
    Add = 0,

    Xor = 1
}
