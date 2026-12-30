namespace CyutieVM.Core.Compile.ParserTricks;

/// <summary>Something a build writes that the runtime reads correctly and a tool misreads or fails on.</summary>
internal abstract class ParserTrick
{
    public abstract string Name { get; }

    public abstract ParserTrickLayer Layer { get; }

    /// <summary>
    ///     Gets the part of the image that only one trick can change. It is <c>null</c> if the trick can share it.
    /// </summary>
    public virtual string? Slot => null;

    /// <summary>
    ///     Gets whether the written assembly can still list its types and its own attributes. A trick that breaks
    ///     either has to be selected by name.
    /// </summary>
    public virtual bool KeepsReflection => true;
}
