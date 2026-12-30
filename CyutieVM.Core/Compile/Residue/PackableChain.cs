using CyutieVM.Core.Front.ControlFlow;

namespace CyutieVM.Core.Compile.Residue;

/// <summary>A run of equality tests that may be absorbed into one state tested once.</summary>
internal sealed record PackableChain(
    IReadOnlyList<Block> Absorbed,
    Block WhenAnyFails,
    Block WhenAllHold);
