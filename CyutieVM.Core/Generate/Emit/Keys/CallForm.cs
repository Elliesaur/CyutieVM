namespace CyutieVM.Core.Generate.Emit.Keys;

/// <summary>Names how a reading calls the runtime.</summary>
internal enum CallForm
{
    Direct,

    Pointer,

    Delegate,

    /// <summary>The method is found by a hash of its name and nothing refers to it.</summary>
    Found
}
