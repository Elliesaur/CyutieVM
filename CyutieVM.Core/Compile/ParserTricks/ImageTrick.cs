using CyutieVM.Core.Generate.Emit.Keys;

namespace CyutieVM.Core.Compile.ParserTricks;

internal abstract class ImageTrick : ParserTrick
{
    /// <summary>
    ///     Gets the kind of value the engine takes out of the code of a method or <c>null</c> where the trick has none.
    /// </summary>
    public virtual OfferKind? Gives => null;

    /// <summary>
    ///     Adds what the trick needs to the module before the image is built and its tokens are given out.
    /// </summary>
    public virtual void Prepare(ModuleEditor module)
    {
    }

    public abstract void Apply(ImageEditor image);
}
