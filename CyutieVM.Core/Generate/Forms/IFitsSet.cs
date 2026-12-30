using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Forms;

/// <summary>
///     Determines whether a form may be chosen for a set. A form that needs a fact about the build implements it.
/// </summary>
internal interface IFitsSet
{
    bool Fits(RequirementSet set);
}
