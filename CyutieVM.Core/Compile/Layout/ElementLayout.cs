using AsmResolver.DotNet;
using CyutieVM.Core.Front.Arrays;

namespace CyutieVM.Core.Compile.Layout;

/// <summary>Represents how the arrays of a program keep their elements in the engine's cells.</summary>
internal sealed class ElementLayout
{
    private ElementLayout(bool packsOneByte)
    {
        PacksOneByte = packsOneByte;
    }

    public static ElementLayout CellEach { get; } = new(false);

    /// <summary>Gets whether an array of a one-byte element keeps eight elements to a cell.</summary>
    public bool PacksOneByte { get; }

    /// <summary>
    ///     Returns the layout of a module's arrays. Every body is read because all code that addresses the engine's
    ///     memory must agree on it.
    /// </summary>
    public static ElementLayout Of(ModuleDefinition module)
    {
        return new ElementLayout(OneByteArrays.MayPack(module.GetAllTypes().SelectMany(type => type.Methods)));
    }

    public bool Packs(ITypeDescriptor? element)
    {
        return PacksOneByte && OneByteArrays.IsOneByte(element);
    }
}
