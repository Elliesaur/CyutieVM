using CyutieVM.Core.Compile.Layout;
using CyutieVM.Core.Crypto.Primitives;
using CyutieVM.Core.Vm;

namespace CyutieVM.Core.Compile.Calls;

/// <summary>Chooses a method's <see cref="CallConvention" /> from its program index and the build seed.</summary>
internal static class CallConventionSelector
{
    /// <summary>The number of arguments that get a register or slot of their own.</summary>
    public const int MaxArguments = RegisterLayout.LongestArgumentRun;

    public const int SpillSlotCount = 64;

    /// <summary>The maximum number of cells a method may reserve for its own fixed regions.</summary>
    public const int ReservedCellCeiling = 256;

    public static CallConvention For(int methodId, ulong seed, RegisterLayout? registers = null)
    {
        return For(methodId, seed, MaxArguments, registers);
    }

    public static CallConvention For(
        int methodId, ulong seed, int argumentSlots, RegisterLayout? registers = null)
    {
        var random = new SeededRandom(seed, unchecked((ulong)methodId));
        var registerPool = (registers ?? RegisterLayout.Canonical).Allocatable;

        var rotation = random.Next(registerPool.Count);
        var reversed = random.NextBoolean();
        var pool = Rotate(registerPool, rotation, reversed);
        var cursor = 0;

        byte NextRegister()
        {
            return pool[cursor++ % pool.Length];
        }

        // The saved return address and the saved frame pointer always need a memory slot.
        var memorySlotsNeeded = 2;

        var argumentIsMemory = new bool[MaxArguments];
        var argumentRegister = new byte[MaxArguments];
        for (var i = 0; i < MaxArguments; i++)
        {
            var inMemory = random.Next(3) == 0;
            argumentIsMemory[i] = inMemory;
            if (inMemory) memorySlotsNeeded++;
            else argumentRegister[i] = NextRegister();
        }

        var returnInMemory = random.NextBoolean();
        var returnRegister = returnInMemory ? default : NextRegister();
        if (returnInMemory) memorySlotsNeeded++;

        var calleeSavedCount = random.Next(3);
        var calleeSavedRegisters = new byte[calleeSavedCount];
        for (var i = 0; i < calleeSavedCount; i++)
            calleeSavedRegisters[i] = NextRegister();
        memorySlotsNeeded += calleeSavedCount;

        // The reserved low cells are the same in every method. A faulting callee can record its exception without
        // knowing the caller's convention.
        var slots = Shuffle(memorySlotsNeeded, random);
        var nextSlotIndex = 0;

        int NextOffset()
        {
            return slots[nextSlotIndex++] + CallConvention.ReservedLowCells;
        }

        var savedRaOffset = NextOffset();
        var savedFpOffset = NextOffset();

        var arguments = new ValueLocation[Math.Max(MaxArguments, argumentSlots)];
        for (var i = 0; i < MaxArguments; i++)
            arguments[i] = argumentIsMemory[i]
                ? ValueLocation.Slot(NextOffset())
                : ValueLocation.Reg(argumentRegister[i]);

        var returnValue = returnInMemory ? ValueLocation.Slot(NextOffset()) : ValueLocation.Reg(returnRegister);

        var calleeSaved = new (byte Register, int FrameOffset)[calleeSavedCount];
        for (var i = 0; i < calleeSavedCount; i++)
            calleeSaved[i] = (calleeSavedRegisters[i], NextOffset());

        var padding = random.Next(4);

        var spillBaseOffset = memorySlotsNeeded + CallConvention.ReservedLowCells + padding;

        // The layout of the overflow band is chosen last to keep every earlier choice independent of the argument
        // count.
        var overflowCount = Math.Max(0, argumentSlots - MaxArguments);
        var overflowDescends = random.NextBoolean();
        var overflowStride = 1 + random.Next(2);
        var overflowOrder = Shuffle(overflowCount, random);

        var overflowBase = spillBaseOffset + SpillSlotCount;
        var overflowCells = overflowCount == 0 ? 0 : (overflowCount - 1) * overflowStride + 1;
        for (var i = 0; i < overflowCount; i++)
        {
            var position = overflowOrder[i] * overflowStride;
            var offset = overflowDescends
                ? overflowBase + overflowCells - 1 - position
                : overflowBase + position;
            arguments[MaxArguments + i] = ValueLocation.Slot(offset);
        }

        return new CallConvention
        {
            MethodId = methodId,
            SavedRaOffset = savedRaOffset,
            SavedFpOffset = savedFpOffset,
            Arguments = arguments,
            ReturnValue = returnValue,
            CalleeSaved = calleeSaved,
            SpillBaseOffset = spillBaseOffset,
            SpillSlotCount = SpillSlotCount,
            FrameSize = spillBaseOffset + SpillSlotCount + overflowCells
        };
    }

    private static byte[] Rotate(IReadOnlyList<byte> source, int amount, bool reversed)
    {
        var rotated = new byte[source.Count];
        for (var i = 0; i < source.Count; i++)
            rotated[i] = source[(i + amount) % source.Count];
        if (reversed) Array.Reverse(rotated);
        return rotated;
    }

    private static int[] Shuffle(int count, SeededRandom random)
    {
        var slots = Enumerable.Range(0, count).ToArray();
        random.Shuffle<int>(slots);

        return slots;
    }
}
