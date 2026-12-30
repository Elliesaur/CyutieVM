namespace CyutieVM.Core.Vm.TinyVm;

internal static class Key
{
    internal const int TableCount = 8;

    internal const int OpcodeCount = 32;

    /// <summary>The number of one byte permutation entries in each value.</summary>
    internal const int EntriesPerWord = 8;

    internal const int WordsPerTable = (OpcodeCount + EntriesPerWord - 1) / EntriesPerWord;

    internal const int RegionShift = 23;

    /// <summary>The slot used where a body resolves nothing and the values are emitted as compiled.</summary>
    internal const int UnresolvedSlot = -1;

    /// <summary>Gets the index of the body that runs one region of the program.</summary>
    internal static int SlotForVariant(int region, int bodies)
    {
        return bodies < 1 ? 0 : region % bodies;
    }

    internal static ulong Step(ulong s)
    {
        return Derive(s, 1);
    }

    internal static ulong First(ulong s)
    {
        return Derive(s, 2);
    }

    internal static ulong Second(ulong s)
    {
        return Derive(s, 3);
    }

    internal static ulong Derive(ulong s, int which)
    {
        // The index is folded into the multiplier to keep a zero seed from giving a multiplier of one. The multiplier
        // is forced odd because each multiply by an even word loses a bit. Keep this to two operations because it runs
        // twice for every cell a level touches.
        var m = (s ^ ((ulong)(which + 1) << 40)) | 1UL;

        var z = unchecked(s + ((ulong)which * m));
        z = unchecked((z ^ (z >> 31)) * m);

        return (z ^ (z >> 29)) | 1UL;
    }

    internal static ulong Mix(ulong x, ulong step, ulong first, ulong second)
    {
        var z = unchecked(x + step);
        z = unchecked((z ^ (z >> 32)) * first);
        z = unchecked((z ^ (z >> 29)) * second);
        return z ^ (z >> 32);
    }

    /// <summary>Builds the dispatch permutations packed at one byte per entry and masked.</summary>
    internal static long[] BuildTables(ulong s, int n)
    {
        var step = Step(s);
        var first = First(s);
        var second = Second(s);
        var hold = unchecked((long)step);
        var t = new long[n * WordsPerTable];
        var p = new byte[OpcodeCount];
        for (var i = 0; i < n; i++)
        {
            for (byte j = 0; j < OpcodeCount; j++) p[j] = j;

            var st = Mix(unchecked(s + ((ulong)i * step)), step, first, second);
            for (var j = OpcodeCount - 1; j > 0; j--)
            {
                var k = (int)(st % (ulong)(j + 1));
                (p[j], p[k]) = (p[k], p[j]);
                st = Mix(st, step, first, second);
            }

            for (var w = 0; w < WordsPerTable; w++)
            {
                var packed = 0L;
                for (var e = 0; e < EntriesPerWord; e++)
                    packed |= (long)p[(w * EntriesPerWord) + e] << (e * 8);

                t[(i * WordsPerTable) + w] = packed ^ hold;
            }
        }

        return t;
    }

    internal static int PickSlot(ulong s, int rn, int wi, int off, int n, ulong step)
    {
        // The sum starts from a chosen value to keep the seed out of the immediate that variant zero folds. The variant
        // is multiplied by a value used nowhere else to keep the seed out of bodies that contain the sum and the mixing
        // values. The step is passed in to avoid deriving it for every instruction.
        var first = First(s);
        var second = Second(s);
        var k = Mix(
            unchecked(first
                      + ((ulong)(uint)rn << RegionShift)
                      + ((uint)wi * Derive(s, 0))
                      + ((uint)off * step)),
            step, first, second);
        return (int)(k % (ulong)n);
    }

    internal static long MaskCell(ulong s, long x)
    {
        return MaskCell(s, x, Step(s), First(s));
    }

    internal static long MaskCell(ulong s, long x, ulong step, ulong first)
    {
        var z = unchecked(s + ((ulong)x * step));
        z ^= z >> 29;
        z = unchecked(z * first);
        return unchecked((long)(z ^ (z >> 32)));
    }

    internal static ulong ReadTableWord(long[] t, ulong s, int rn, int wi, int off, int word)
    {
        var step = Step(s);

        return unchecked((ulong)(
            t[(PickSlot(s, rn, wi, off, TableCount, step) * WordsPerTable) + word] ^ (long)step));
    }
}
