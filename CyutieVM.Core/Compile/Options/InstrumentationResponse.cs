namespace CyutieVM.Core;

/// <summary>Specifies what an artifact does about a rewriting framework or a profiler it finds.</summary>
public enum InstrumentationResponse
{
    /// <summary>No checks and no binding.</summary>
    Ignored,

    /// <summary>The run stops at the entry and names what it found.</summary>
    Loud,

    /// <summary>The run goes on and computes wrong values.</summary>
    Silent
}
