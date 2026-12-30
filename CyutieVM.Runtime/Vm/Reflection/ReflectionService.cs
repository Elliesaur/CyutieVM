namespace CyutieVM.Core.Vm.Reflection;

/// <summary>Serves identity-only reflection facts from a per-type token without a name or a CLR object.</summary>
public static class ReflectionService
{
    /// <summary>Gets the identity token that the allocation site of a reflected type writes into the header.</summary>
    /// <param name="typeId">The compiler's dense type identifier.</param>
    /// <param name="seed">The whole-program diversification seed.</param>
    /// <returns>The type's identity token.</returns>
    public static TypeToken TokenFor(int typeId, ulong seed)
    {
        return new TypeToken(MemoryMap.OpaqueKeyFor(typeId, seed));
    }

    /// <summary>
    ///     Gets the token of a type that <c>Activator</c> can construct. It includes the instance size and constructor
    ///     index.
    /// </summary>
    /// <param name="typeId">The compiler's dense type identifier.</param>
    /// <param name="seed">The whole-program diversification seed.</param>
    /// <param name="size">The instance size in cells for the bump allocation.</param>
    /// <param name="ctorMethodIndex">The constructor's method program index.</param>
    /// <returns>The type's Activator token.</returns>
    public static TypeToken ActivatorTokenFor(int typeId, ulong seed, int size, int ctorMethodIndex)
    {
        return new TypeToken(MemoryMap.OpaqueKeyFor(typeId, seed), size, ctorMethodIndex);
    }
}
