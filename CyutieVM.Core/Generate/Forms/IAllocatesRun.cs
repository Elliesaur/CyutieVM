using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Forms;

/// <summary>
///     Declares the fewest positions of the dynamic class that a form obtaining runs from the grant needs.
/// </summary>
internal interface IAllocatesRun
{
    /// <summary>Returns the fewest positions the grant allocates for this form under any choice over a set.</summary>
    long AllocatedFor(RequirementSet set);
}
