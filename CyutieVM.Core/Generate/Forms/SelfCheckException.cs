namespace CyutieVM.Core.Generate.Forms;

/// <summary>Represents a build whose generator disagrees with itself.</summary>
internal sealed class SelfCheckException : Exception
{
    public SelfCheckException(string reason)
        : base(reason)
    {
    }
}
