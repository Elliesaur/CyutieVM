using AsmResolver.DotNet;

namespace CyutieVM.Core.Compile.Fallbacks;

/// <summary>A method the compiler could not virtualize and kept as a renamed CLR method.</summary>
internal sealed record FallbackMethod(string OriginalName, string RenamedTo, MethodDefinition Method, string Reason);
