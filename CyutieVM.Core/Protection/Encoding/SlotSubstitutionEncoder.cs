using CyutieVM.Core.Compile.Describing;
using CyutieVM.Core.Vm;
using CyutieVM.Core.Vm.TinyVm;

namespace CyutieVM.Core.Protection.Encoding;

/// <summary>
///     Substitutes opcodes ahead of time for the body that reads them. No page-in substitution is needed.
/// </summary>
internal static class SlotSubstitutionEncoder
{
    internal static Instruction[] Encode(
        IReadOnlyList<Instruction> code, IReadOnlyList<int> regions, ulong seed, Reading reading)
    {
        if (!reading.Resolves) return [.. code];

        var tables = Key.BuildTables(seed, Key.TableCount);

        return OpcodeRewrite.Map(code, regions, (semantic, region, offset) =>
            (Opcode)SubstituteByte(tables, seed, region, reading.SlotOf(region), offset, (byte)semantic));
    }

    internal static Instruction[] Decode(
        IReadOnlyList<Instruction> code, IReadOnlyList<int> regions, ulong seed, Reading reading)
    {
        if (!reading.Resolves) return [.. code];

        var tables = Key.BuildTables(seed, Key.TableCount);

        return OpcodeRewrite.Map(code, regions, (written, region, offset) =>
            (Opcode)Entry(tables, seed, region, reading.SlotOf(region), offset, (byte)written));
    }

    internal static void Encode(long[] words, IReadOnlyList<int> regions, ulong seed, Reading reading)
    {
        if (!reading.Resolves) return;

        var tables = Key.BuildTables(seed, Key.TableCount);
        var region = 0;
        for (var at = 0; at < words.Length; at++)
        {
            while (region + 1 < regions.Count && regions[region + 1] <= at) region++;

            var offset = at - regions[region];
            words[at] = (words[at] & ~0xFFL)
                        | SubstituteByte(tables, seed, region, reading.SlotOf(region), offset,
                            (byte)(words[at] & 0xFF));
        }
    }

    private static byte SubstituteByte(
        long[] tables, ulong seed, int region, int slot, int offset, byte canonical)
    {
        var chosen = SlotDescription.For(seed, region, slot, offset, Key.TableCount);

        for (var word = 0; word < Key.WordsPerTable; word++)
        {
            var packed = TableWord(tables, seed, chosen, word);

            for (var e = 0; e < Key.EntriesPerWord; e++)
                if ((byte)((packed >> (e * 8)) & 0xFF) == canonical)
                    return (byte)((word * Key.EntriesPerWord) + e);
        }

        throw new NotSupportedException(
            $"Opcode {canonical} is outside the {Key.OpcodeCount} a dispatch permutation covers and no substitution of "
            + "it exists. A set that encodes an instruction above that bound cannot be written this way.");
    }

    private static byte Entry(long[] tables, ulong seed, int region, int slot, int offset, byte written)
    {
        var packed = TableWord(
            tables, seed, SlotDescription.For(seed, region, slot, offset, Key.TableCount),
            written / Key.EntriesPerWord);

        return (byte)((packed >> ((written % Key.EntriesPerWord) * 8)) & 0xFF);
    }

    private static ulong TableWord(long[] tables, ulong seed, int chosen, int word)
    {
        return unchecked((ulong)(
            tables[(chosen * Key.WordsPerTable) + word] ^ (long)SeedWords.Step(seed)));
    }
}
