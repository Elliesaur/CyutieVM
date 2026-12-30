using CyutieVM.Core.Values;

namespace CyutieVM.Core.Front.Cil;

/// <summary>The decoded form of one <c>conv.*</c> opcode.</summary>
internal readonly record struct ConvSpec(int? WidthBits, bool Signed, Width ResultWidth);
