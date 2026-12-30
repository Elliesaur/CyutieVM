namespace CyutieVM.Core.Generate.Emit.Keys;

/// <summary>Names what the parser tricks offer the engine.</summary>
internal enum OfferKind
{
    Signatures,

    /// <summary>What a method a trick added returns.</summary>
    Results,

    Bytes,

    /// <summary>The code of a method and where its protected regions lie.</summary>
    Code
}
