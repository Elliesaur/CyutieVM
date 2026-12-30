using CyutieVM.Core.Compile.ExceptionHandling;

namespace CyutieVM.Core.Select.Fixups;

/// <summary>
///     The placeholder ADD at <see cref="InstructionIndex" /> that the layout patches to the base of this method plus
///     <see cref="LocalAddress" />. It has no <see cref="HandlerTable" /> row.
/// </summary>
internal readonly record struct CodeAddressFixup(int InstructionIndex, int LocalAddress);
