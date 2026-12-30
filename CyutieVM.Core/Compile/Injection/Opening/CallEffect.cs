namespace CyutieVM.Core.Compile.Injection.Opening;

/// <summary>How a call affects whether the statement around it may be moved.</summary>
internal enum CallEffect
{
    /// <summary>The call writes, throws, allocates or cannot be read. Nothing moves past it.</summary>
    Refused,

    /// <summary>The call touches nothing outside its own frame.</summary>
    Settled,

    /// <summary>The call writes nothing but reads a field or a static.</summary>
    Reads
}
