using AsmResolver.DotNet;
using CyutieVM.Core.Select;

namespace CyutieVM.Core.Compile.Fallbacks;

internal sealed record UntypedFallbackPlan(
    MethodDefinition Method,
    LoweredMethod Lowered,
    int Index,
    bool NeedsFaults,
    bool NeedsMemory,
    bool NeedsHostCall);
