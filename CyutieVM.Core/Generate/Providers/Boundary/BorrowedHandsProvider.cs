using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Providers.Boundary;

/// <summary>Has ordinary framework helpers run the host's side of a request. Each request picks another one.</summary>
internal sealed class BorrowedHandsProvider : OneEntryProvider, IFitsSet
{
    public const string Name = "borrowed-hands";

    public override string Form => Name;

    public override bool BorrowsHands => true;

    protected override ulong Domain => 0x42_4F_52_52_48_41_4E_44UL;

    // A level compiles the engine below it again and cannot run what calls back out of the framework.
    public string? GetMisfitReason(RequirementSet set)
    {
        return set.LevelsRequested == 0 ? null : "It does not work together with --depth";
    }
}
