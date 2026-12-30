namespace CyutieVM.Core.Generate.Forms;

/// <summary>Represents forms that do not compose or a program that a form cannot take.</summary>
internal sealed class FormCompositionException : Exception
{
    public FormCompositionException(string reason)
        : base(reason)
    {
    }
}
