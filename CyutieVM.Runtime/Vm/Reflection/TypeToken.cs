namespace CyutieVM.Core.Vm.Reflection;

/// <summary>
///     Represents reflection data for one type. It is a token with a size and a constructor index for a constructible
///     type.
/// </summary>
/// <param name="Key">The opaque per-type identity token.</param>
/// <param name="Size">The instance size in cells. 0 when not Activator-constructible.</param>
/// <param name="CtorMethodIndex">The constructor's method program index. -1 when there is none.</param>
public readonly record struct TypeToken(long Key, int Size = 0, int CtorMethodIndex = -1);
