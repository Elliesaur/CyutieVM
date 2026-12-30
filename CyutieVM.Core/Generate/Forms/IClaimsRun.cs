using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Forms;

/// <summary>Declares the fewest positions of one class that a form with a run outside the grant needs.</summary>
internal interface IClaimsRun
{
    long ClaimsFor(LifetimeClass lifetime, RequirementSet set);
}
