using CyutieVM.Core.Compile.Layout;

namespace CyutieVM.Core.Compile.Calls;

/// <summary>
///     Represents the payload of an <c>Activator.CreateInstance(typeof(T))</c> stack instruction.
/// </summary>
internal sealed class ActivatorInfo
{
    public required TypeShape Shape { get; init; }

    /// <summary>Gets the program index of the constructor. The new object is its receiver.</summary>
    public required int CtorMethodIndex { get; init; }
}
