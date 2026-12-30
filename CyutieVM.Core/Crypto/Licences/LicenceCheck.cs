namespace CyutieVM.Core;

/// <summary>Represents what an artifact's watermark says about the licence it was built under.</summary>
/// <param name="Licensee">The licensee the mark names.</param>
/// <param name="Serial">The serial of the licence that signed the mark. It is <c>null</c> when none did.</param>
/// <param name="Refusal">
///     The reason the authority does not stand behind the build. It is <c>null</c> when it does.
/// </param>
public sealed record LicenceCheck(string Licensee, string? Serial, string? Refusal);
