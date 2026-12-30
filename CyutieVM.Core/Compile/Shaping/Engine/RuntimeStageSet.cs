using CyutieVM.Core.Compile.Injection;
using CyutieVM.Core.Protection.Model;
using CyutieVM.Core.Vm;

namespace CyutieVM.Core.Compile.Shaping.Engine;

internal sealed class RuntimeStageSet
{
    private RuntimeStageSet(
        RuntimeGuardStripper guards,
        RuntimeRaiseReport survivors,
        ProtectionStages stages)
    {
        Guards = guards;
        RaiseReport = survivors;
        Stages = stages;
    }

    public RuntimeGuardStripper Guards { get; }

    public RuntimeRaiseReport RaiseReport { get; }

    public ProtectionStages Stages { get; }

    public static RuntimeStageSet For(
        RuntimeNeeds needs, BoundaryLayout boundary, IReadOnlyList<IProtectionStage>? additional)
    {
        var guards = new RuntimeGuardStripper();
        var survivors = new RuntimeRaiseReport();
        var roundTrip = new RuntimeRoundTrip(
            needs.RoundTripBodies, boundary, needs.RoundTripPasses, needs.Hardening, needs.HardeningBudget);

        return new RuntimeStageSet(guards, survivors, new ProtectionStages
        {
            Erasure =
            [
                new RuntimeMetadataStripper(),
                ..needs.Guarding ? (IProtectionStage[])[] : [new SecretRegistrationStripper()],
                guards,
                new RuntimeInterfaceStripper()
            ],
            Dissolution =
            [
                new InjectedReachability(),
                new RuntimeTypeMerger()
            ],
            Shaping =
            [
                roundTrip, new RuntimeInliner(), new RuntimeSignatureDraw(),
                new RuntimeEnumDissolver(), new InjectedResidue()
            ],
            Naming =
            [
                survivors,
                new RuntimeMessageStripper(),
                new RuntimeRenamer(),
                new RuntimeAttributeStripper()
            ],
            Diversification =
            [
                new RuntimeOpeningShuffler(),
                ..needs.Foldable.ZeroTerms ? (IProtectionStage[])[new RuntimeMbaDiversifier()] : [],
                .. needs.Foldable.BodySplits ? (IProtectionStage[])[new RuntimeBodyDiversifier()] : [],
                new RuntimeBranchHardener() { Identities = needs.Foldable.IdentityPredicates }
            ],
            Shuffling =
            [
                new RuntimeMemberShuffler(), new RuntimeHandlerLayout(), new RuntimeRegionWrap()
            ],
            Caller = additional ?? []
        });
    }
}
