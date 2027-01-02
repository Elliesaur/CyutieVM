namespace CyutieVM.Core.Generate.Forms;

/// <summary>An Identity form whose stored values depend on the bases and interfaces the types share.</summary>
internal interface IFamilyForm : IIdentityForm
{
    ITypeTags TagsOver(TypeFamilies families, FormParameters parameters);
}
