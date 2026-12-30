namespace CyutieVM.Core.Generate.Forms;

/// <summary>Gives every entry that may run beside another an activation of its own.</summary>
internal interface IIsolationForm : IFormProvider
{
    IsolationShape Shape(FormParameters parameters);
}
