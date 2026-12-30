using CyutieVM.Core.Compile.Injection;

namespace CyutieVM.Core.Generate.Forms;

internal sealed class EngineOutput
{
    public required InjectedRuntime Injected { get; init; }

    public required bool IsLibrary { get; init; }

    /// <summary>Gets whether this build stacks the whole program at a level.</summary>
    public required bool Deepening { get; init; }

    /// <summary>Gets whether this build placed any method at a level of its own.</summary>
    public required bool Levelling { get; init; }
}
