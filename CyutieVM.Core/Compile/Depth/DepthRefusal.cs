using AsmResolver.DotNet;

namespace CyutieVM.Core.Compile.Depth;

/// <summary>A method that requested a level and the reason it was refused.</summary>
internal sealed record DepthRefusal(MethodDefinition Method, int Level, string Reason);
