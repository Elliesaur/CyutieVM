using CyutieVM.Core.Vm.Blocks;

namespace CyutieVM.Core;

/// <summary>Identifies which of a set of candidate marks a leaked artifact was built under.</summary>
public static class WatermarkIdentifier
{
    /// <summary>Finds the candidate mark a blob was built under.</summary>
    /// <param name="blob">The serialized program from the leaked artifact.</param>
    /// <param name="candidates">The marks to test with the schedule rooted at each.</param>
    /// <returns>The matching candidate's mark. It is <c>null</c> when no candidate matches.</returns>
    /// <exception cref="ArgumentNullException">Occurs when either argument is <c>null</c>.</exception>
    public static Mark? Identify(byte[] blob, IEnumerable<KeySchedule> candidates)
    {
        if (blob is null) throw new ArgumentNullException(nameof(blob));
        if (candidates is null) throw new ArgumentNullException(nameof(candidates));

        // Each candidate reads the blob under its own seed. The field order and endianness of the container derive from
        // it.
        foreach (var candidate in candidates)
            try
            {
                var (code, _, regions, blocks, chained, _, _) =
                    BlobDecoder.Load(blob, candidate.DiversificationSeed);
                if (blocks is not null
                    && Decrypts(blocks, regions, chained!, code.Length, candidate.DiversificationSeed))
                    return candidate.Mark;
            }
            catch (Exception ex) when (ex is InvalidDataException or EndOfStreamException
                                           or IOException or OverflowException or ArgumentException)
            {
                // A layout this seed does not describe counts as a key that does not decrypt.
            }

        return null;
    }

    private static bool Decrypts(
        byte[][] blocks, IReadOnlyList<int> regions, bool[] chained, int programLength, ulong seed)
    {
        if (blocks.Length != regions.Count || chained.Length != regions.Count) return false;

        // Use a fresh decryptor per candidate so a wrong one leaves no state behind.
        var decryptor = RollingBlockEncryption.OverRegions(blocks, seed, chained);

        for (var region = 0; region < blocks.Length; region++)
        {
            if (chained[region]) continue;

            var end = region + 1 < regions.Count ? regions[region + 1] : programLength;
            var key = 0UL;

            try
            {
                // The decoded count must agree with the region table.
                byte[]? buffer = null;
                var plain = decryptor.EnterBlock(region, ref key, ref buffer).ToArray();
                if (BlobDecoder.LoadBlock(plain).Length != end - regions[region]) return false;
            }
            catch (InvalidDataException)
            {
                return false;
            }
        }

        return true;
    }
}
