using CyutieVM.Core.Front.Ssa;
using CyutieVM.Core.Values;

namespace CyutieVM.Core.Select.Phi;

/// <summary>Represents the copy of a phi's incoming value into its result on one predecessor edge.</summary>
internal readonly record struct PhiCopy(SsaValue Dst, SsaValue Src, Value? Constant = null);
