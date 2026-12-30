namespace CyutieVM.Core;

/// <summary>Specifies how a build's levels relate to the instruction set the host itself runs.</summary>
public enum NestingMode
{
    /// <summary>
    ///     Every set a level chooses contains what an interpreter depends on. An inner operation is forwarded to an
    ///     outer one and costs a single instruction.
    /// </summary>
    Forwarded = 0,

    /// <summary>
    ///     The host runs a set with fewer operations than the levels beneath use. Their operations are synthesized from
    ///     the host's.
    /// </summary>
    True
}
