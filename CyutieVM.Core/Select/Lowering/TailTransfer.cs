using CyutieVM.Core.EGraph;

namespace CyutieVM.Core.Select.Lowering;

/// <summary>Describes a <c>jmp</c> that transfers this frame to another method.</summary>
internal readonly record struct TailTransfer(int CalleeIndex, IReadOnlyList<EClassId> Arguments);
