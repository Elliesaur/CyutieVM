using AsmResolver.DotNet;
using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Protection.Model;

namespace CyutieVM.Core.Compile.Shaping.Engine;

/// <summary>Runs the protections an emitted engine gets over the types that engine declared.</summary>
internal sealed class EmittedEngineShaping : IEmissionShaping
{
    private readonly EngineHardening _hardening;
    private readonly ProtectionPlan _plan;
    private readonly RuntimeShaping _shaping;

    public EmittedEngineShaping(
        KeySchedule keys, InjectedNameStyle style, ProtectionPlan plan, EngineHardening hardening,
        bool foldsItsNames)
    {
        // Nothing selected here deletes a member or folds a type. A walk needs no roots or root types.
        _hardening = hardening;
        _shaping = new RuntimeShaping(keys, [], [], style);
        _plan = plan;
        FoldsNames = foldsItsNames;
        ReadsImage = ProtectionOrder.Of(ProtectionRegistry.Describe(), plan)
            .Any(selected => selected.Protection.Name == ProtectionRegistry.Integrity);
    }

    public bool ReadsImage { get; }

    public bool FoldsNames { get; }

    public IReadOnlyList<string> Statements => _hardening.Tally.Statements();

    public int Shape(IReadOnlyList<TypeDefinition> emitted, EnginePredicates predicates)
    {
        var pipeline = new RuntimeShapingPipeline(ProtectionRegistry.Of(Stages(_hardening, predicates)), _plan);

        if (!ReferenceEquals(pipeline.Run(emitted, _shaping), emitted))
            throw new NotSupportedException(
                "A protection over the emitted engine returned a different set of types from the one it was given. The "
                + "engine contains routines the module no longer declares.");

        return predicates.Words?.Reads ?? 0;
    }

    private static ProtectionStages Stages(EngineHardening hardening, EnginePredicates predicates)
    {
        var rewriter = new OperatorRewriter(hardening.Generations, hardening.Tally);

        return new ProtectionStages
        {
            Erasure = [],
            Dissolution = [],
            Shaping = [new EmittedInliner(predicates)],
            Naming = [],
            Diversification =
            [
                new RuntimeOpeningShuffler(),
                new EngineLiveMasks(predicates),
                new EngineImageBinder(predicates),
                .. hardening.Foldable.ZeroTerms ? (IProtectionStage[])[new RuntimeMbaDiversifier()] : [],
                .. hardening.Foldable.BodySplits ? (IProtectionStage[])[new RuntimeBodyDiversifier()] : [],
                new RuntimeBranchHardener(chosen: true, predicates) { Identities = hardening.Foldable.IdentityPredicates },
                .. hardening.Foldable.RespelledArms ? (IProtectionStage[])[new EngineDispersal(hardening, rewriter)] : [],
                new EngineSplitArms(hardening, predicates),
                new EngineConstantEncoder(hardening, predicates),
                new EngineEdgeHardener(hardening, predicates),
                new EngineValueEncoder(hardening, predicates),
                new EngineMbaDiversifier(hardening, rewriter, predicates),
                new EngineNumberTricks(hardening.NumberTricks, predicates)
            ],
            Shuffling =
            [
                new RuntimeMemberShuffler(), new RuntimeHandlerLayout(), new RuntimeRegionWrap(predicates.PreservesTailCalls)
            ]
        };
    }
}
