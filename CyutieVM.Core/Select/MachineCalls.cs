using AsmResolver.DotNet;

namespace CyutieVM.Core.Select;

/// <summary>Contains the methods a written body calls in its own program.</summary>
internal sealed record MachineCalls(IReadOnlyList<IMethodDescriptor> Callees);
