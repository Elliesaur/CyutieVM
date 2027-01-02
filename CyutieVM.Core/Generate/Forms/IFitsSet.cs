using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Forms;

/// <summary>
///     Determines whether a form may be chosen for a set. A form that needs a fact about the build implements it.
/// </summary>
internal interface IFitsSet
{
    /// <summary>Returns why the form does not fit a set or <c>null</c> when it fits.</summary>
    string? GetMisfitReason(RequirementSet set);
}
