namespace CyutieVM.Core.Compile.Residue;

internal sealed record ChainSurvey(
    IReadOnlyList<PackableChain> Chains,
    IReadOnlyList<ChainRefusal> Refusals);
