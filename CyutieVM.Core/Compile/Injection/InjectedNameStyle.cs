
namespace CyutieVM.Core;

/// <summary>Specifies how the injected copy's members are named.</summary>
public enum InjectedNameStyle
{
    /// <summary>Twelve letters chosen per member from the build's key schedule.</summary>
    Chosen,

    /// <summary>A chosen name that keeps the replaced name for reading an artifact.</summary>
    Traceable,

    /// <summary>Names that form a picture down the member lists a decompiler sorts.</summary>
    Art,

    /// <summary>Names that look like ordinary code for a component the artifact does not contain.</summary>
    Misleading
}
