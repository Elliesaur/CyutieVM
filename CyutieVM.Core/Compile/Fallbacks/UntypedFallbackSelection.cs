using AsmResolver.DotNet;

namespace CyutieVM.Core.Compile.Fallbacks;

/// <summary>The kept bodies to write as untyped IL. They are chosen before the runtime is injected.</summary>
internal sealed record UntypedFallbackSelection(IReadOnlyList<UntypedFallbackPlan> Plans)
{
    public static UntypedFallbackSelection None { get; } = new([]);

    public bool NeedsFaults => Plans.Any(plan => plan.NeedsFaults);

    public bool NeedsMemory => Plans.Any(plan => plan.NeedsMemory);

    public bool NeedsHostCall => Plans.Any(plan => plan.NeedsHostCall);

    public bool CallsHost(MethodDefinition method)
    {
        return Plans.Any(plan => plan.NeedsHostCall && ReferenceEquals(plan.Method, method));
    }
}
