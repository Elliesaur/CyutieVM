namespace CyutieVM.Core.Generate.Forms;

/// <summary>Writes the seed material and derives the values that both sides read.</summary>
internal interface ISeedForm : IFormProvider
{
    IReadOnlyList<byte> WriteKeyBytes(ulong seed, FormParameters parameters);

    /// <summary>Returns the seed an artifact recovers from the material this form wrote for one build.</summary>
    ulong Recovered(ulong seed, FormParameters parameters);

    /// <summary>Derives one value of a domain as the emitted reader does.</summary>
    ulong Derive(ulong seed, string domain, int ordinal, FormParameters parameters);

    /// <summary>Derives one value of a numeric domain as the emitted reader does.</summary>
    ulong DeriveWord(ulong seed, ulong domain, int ordinal, FormParameters parameters);
}
