namespace CyutieVM.Core.Front.Analysis;

internal enum NonRaisingStep
{
    Quiet,

    Loud,

    /// <summary>A call to a method of the module that must be quiet too.</summary>
    Call
}
