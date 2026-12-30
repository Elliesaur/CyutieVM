namespace CyutieVM.Core.Generate.Emit;

/// <summary>
/// The exception thrown when a target cannot realise what an API requires or a body is already malformed.
/// </summary>
internal sealed class EmissionException : Exception
{
    public EmissionException(string reason)
        : base(reason)
    {
    }

    public EmissionException(string reason, Exception refused)
        : base(reason, refused)
    {
    }
}
