using CyutieVM.Core.Vm.TinyVm;
namespace CyutieVM.Core.Vm;

/// <summary>Represents the per build bit positions of the operand fields in the packed word.</summary>
public sealed class LaneLayout
{
    /// <summary>The width of every field in bits.</summary>
    public const int ByteWidth = 8;

    /// <summary>The fixed bit position of the opcode.</summary>
    public const int OpcodeBase = 0;

    internal const int FirstFieldBit = OpcodeBase + ByteWidth;

    internal const int WordWidth = 64;

    internal const ulong Domain = 0x4C_41_4E_45_4C_41_59_4FUL;

    private LaneLayout(
        int destinationKind, int destinationRegister, int hasSource, int sourceKind, int sourceRegister)
    {
        DestinationKind = destinationKind;
        DestinationRegister = destinationRegister;
        HasSource = hasSource;
        SourceKind = sourceKind;
        SourceRegister = sourceRegister;
    }

    /// <summary>Gets the default layout.</summary>
    public static LaneLayout Canonical { get; } = new(8, 16, 32, 40, 48);

    /// <summary>Gets the bit position of the destination kind and indirect flag.</summary>
    public int DestinationKind { get; }

    /// <summary>Gets the bit position of the destination register.</summary>
    public int DestinationRegister { get; }

    /// <summary>Gets the bit position of the flag that says an instruction has a source.</summary>
    public int HasSource { get; }

    /// <summary>Gets the bit position of the source kind and indirect flag.</summary>
    public int SourceKind { get; }

    /// <summary>Gets the bit position of the source register.</summary>
    public int SourceRegister { get; }

    /// <summary>Chooses the layout for a build.</summary>
    /// <param name="buildSeed">The build seed. Zero selects the default layout.</param>
    /// <returns>The layout for the build.</returns>
    public static LaneLayout FromSeed(ulong buildSeed)
    {
        if (buildSeed == 0) return Canonical;

        var slots = new int[(WordWidth - FirstFieldBit) / ByteWidth];
        for (var i = 0; i < slots.Length; i++)
            slots[i] = FirstFieldBit + i * ByteWidth;

        var state = buildSeed ^ Domain;
        for (var i = slots.Length - 1; i > 0; i--)
        {
            state = Mix(state, buildSeed);
            var j = (int)(state % (ulong)(i + 1));
            (slots[i], slots[j]) = (slots[j], slots[i]);
        }

        return new LaneLayout(slots[0], slots[1], slots[2], slots[3], slots[4]);
    }

    private static ulong Mix(ulong state, ulong seed)
    {
        return Key.Mix(state, Key.Step(seed), Key.First(seed), Key.Second(seed));
    }
}
