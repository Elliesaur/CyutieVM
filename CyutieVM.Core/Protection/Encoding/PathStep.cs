namespace CyutieVM.Core.Protection.Encoding;

/// <summary>One step of the mask a call site applies to the path value it passes on.</summary>
internal readonly record struct PathStep(PathStepOp Op, int Shift);
