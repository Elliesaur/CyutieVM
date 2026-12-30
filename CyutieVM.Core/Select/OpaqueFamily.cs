namespace CyutieVM.Core.Select;

internal enum OpaqueFamily
{
    /// <summary>An identity that is zero for every pair of values.</summary>
    Identity,

    /// <summary>An identity moved to a negative value known at build time.</summary>
    Stepped,

    /// <summary>An identity moved to a negative value chosen at run time.</summary>
    Varying,

    /// <summary>An identity plus a masked live value. The mask is zero on every reachable path.</summary>
    Correlated
}
