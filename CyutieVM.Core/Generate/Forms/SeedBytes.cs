namespace CyutieVM.Core.Generate.Forms;

/// <summary>Adds the watermark a build was issued under to the material a Seed form writes.</summary>
internal static class SeedBytes
{
    public static IReadOnlyList<byte> PrependWatermark(FormParameters parameters, IReadOnlyList<byte> written)
    {
        var watermark = parameters.Watermark;
        if (watermark.Length == 0) return written;

        var led = new byte[watermark.Length + written.Count];
        watermark.Span.CopyTo(led);
        for (var at = 0; at < written.Count; at++) led[watermark.Length + at] = written[at];

        return led;
    }
}
