namespace CyutieVM.Core.Front.Ssa;

internal enum SsaDefKind
{
    /// <summary>The entry value of a parameter or zeroed local with no defining instruction.</summary>
    Entry,

    Assignment,

    Phi
}
