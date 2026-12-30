using CyutieVM.Core.Vm.TinyVm;
namespace CyutieVM.Core.Vm;

/// <summary>Describes one build's register file: the reserved registers and how register values are encoded.</summary>
public sealed class RegisterLayout
{
    private const int CanonicalRegisterCount = 64;

    /// <summary>The longest contiguous run of registers that one call's arguments can need.</summary>
    public const int LongestArgumentRun = 8;

    /// <summary>The number of registers used by the exception protocols.</summary>
    public const int ProtocolRegisterCount = 5;

    private const int ContractArguments = 13;

    private const int DrawAttempts = 64;

    private const ulong Domain = 0x52_45_47_49_53_54_45_52UL;

    private const int FlagsCount = 2;

    private readonly byte[] _allocatable;
    private readonly byte[] _flags;
    private readonly byte[] _protocol;
    private readonly byte[] _reserved;

    private RegisterLayout(
        int registerCount, byte zero, byte returnAddress, byte framePointer, byte[] flags, ulong maskSeed)
    {
        RegisterCount = registerCount;
        Zero = zero;
        ReturnAddress = returnAddress;
        FramePointer = framePointer;
        _flags = flags;

        // These four key indices differ from those used by the cell cloak and the dispatch tables.
        if (maskSeed == 0)
        {
            Multiplier = 1;
            Offset = 0;
            Stride = 0;
            StepsAfterXor = true;
        }
        else
        {
            var odd = Key.Derive(maskSeed, 4);
            Multiplier = unchecked((long)odd);
            Offset = unchecked((long)Key.Derive(maskSeed, 5));
            Stride = unchecked((long)Key.Derive(maskSeed, 6));
            StepsAfterXor = (Key.Derive(maskSeed, 7) & 2UL) == 0;
        }

        _reserved = [zero, returnAddress, framePointer, .. flags];

        List<byte> allocatable = [];
        for (var register = 0; register <= MaxRegister; register++)
            if (!IsReserved((byte)register))
                allocatable.Add((byte)register);

        _allocatable = [.. allocatable];

        _protocol = PickProtocol(_allocatable);
    }

    /// <summary>Gets the default register assignment.</summary>
    public static RegisterLayout Canonical { get; } = new(CanonicalRegisterCount, 0, 14, 15, [16], 0);

    /// <summary>Gets the number of registers in this build's file.</summary>
    public int RegisterCount { get; }

    /// <summary>Gets the highest register number.</summary>
    public byte MaxRegister => (byte)(RegisterCount - 1);

    /// <summary>Gets the register whose reads are hardwired to zero.</summary>
    public byte Zero { get; }

    /// <summary>Gets the register that holds the return address and the halt result.</summary>
    public byte ReturnAddress { get; }

    /// <summary>Gets the register that holds the frame pointer.</summary>
    public byte FramePointer { get; }

    /// <summary>Gets the register that receives a comparison's flags when a region names none.</summary>
    public byte Flags => _flags[0];

    /// <summary>Gets every register that can receive comparison flags in the order a region selects them.</summary>
    public IReadOnlyList<byte> FlagsRegisters => _flags;

    /// <summary>Gets every register a program does not allocate in no particular order.</summary>
    public IReadOnlyList<byte> Reserved => _reserved;

    /// <summary>Gets the registers used by the exception protocols in a fixed order.</summary>
    public IReadOnlyList<byte> Protocol => _protocol;

    /// <summary>Gets the register that holds the key of an in-flight exception while it propagates.</summary>
    public byte PropagateKey => _protocol[0];

    /// <summary>Gets the propagate routine's caller-frame-pointer scratch.</summary>
    public byte PropagateScratchA => _protocol[1];

    /// <summary>Gets the propagate routine's return-address scratch.</summary>
    public byte PropagateScratchB => _protocol[2];

    /// <summary>Gets the register that holds the object of an in-flight exception.</summary>
    public byte PropagateObject => _protocol[3];

    /// <summary>Gets every allocatable register in ascending order.</summary>
    public IReadOnlyList<byte> Allocatable => _allocatable;

    /// <summary>Gets how many arguments an entered method can take in registers.</summary>
    public int EntryArgumentCapacity => Math.Min(ContractArguments, _allocatable.Length);

    /// <summary>Chooses the register file for a build.</summary>
    /// <param name="buildSeed">The build seed.</param>
    /// <returns>The layout for that seed.</returns>
    public static RegisterLayout FromSeed(ulong buildSeed)
    {
        if (buildSeed == 0) return Canonical;

        // Every seed uses the canonical file size.
        const int count = CanonicalRegisterCount;
        var state = buildSeed ^ Domain;
        for (var attempt = 0; attempt < DrawAttempts; attempt++)
        {
            state = Mix(state, buildSeed);
            var zero = (byte)(state % (ulong)count);
            state = Mix(state, buildSeed);
            var returnAddress = (byte)(state % (ulong)count);
            state = Mix(state, buildSeed);
            var framePointer = (byte)(state % (ulong)count);
            var flags = new byte[FlagsCount];
            var clash = false;
            for (var which = 0; which < flags.Length; which++)
            {
                state = Mix(state, buildSeed);
                flags[which] = (byte)(state % (ulong)count);
                if (flags[which] == zero || flags[which] == returnAddress
                                         || flags[which] == framePointer)
                    clash = true;

                for (var earlier = 0; earlier < which; earlier++)
                    if (flags[earlier] == flags[which])
                        clash = true;
            }

            if (zero == returnAddress || zero == framePointer || returnAddress == framePointer) continue;
            if (clash) continue;

            var chosen = new RegisterLayout(count, zero, returnAddress, framePointer, flags, buildSeed);
            if (chosen.Allocatable.Count < ContractArguments) continue;
            if (chosen.NextAllocatableRunStart(0, LongestArgumentRun) + LongestArgumentRun - 1 <= chosen.MaxRegister)
                return chosen;
        }

        throw new NotSupportedException(
            "No draw of the register file under this seed placed the zero, return address, frame pointer and flags "
            + "registers apart with a contiguous argument run inside the file and room for the entry contract's "
            + "arguments in "
            + DrawAttempts
            + " attempts. A build that cannot draw a register file must not ship the canonical one, "
            + "because that is the layout every reader already has.");
    }

    /// <summary>Gets the odd multiplier applied to a stored payload.</summary>
    internal long Multiplier { get; }

    internal long Offset { get; }

    internal long Stride { get; }

    internal bool StepsAfterXor { get; }

    internal long InvertMultiplier()
    {
        return unchecked((long)Reciprocal(unchecked((ulong)Multiplier)));
    }

    internal long MaskFor(byte register)
    {
        return unchecked(Offset ^ (register * Stride));
    }

    /// <summary>Gets the register an entered method's argument at a position arrives in.</summary>
    /// <param name="index">The argument's position counted from zero.</param>
    /// <returns>The register number.</returns>
    /// <exception cref="ArgumentOutOfRangeException">
    ///     Occurs when the position is outside <see cref="EntryArgumentCapacity" />.
    /// </exception>
    public byte EntryArgument(int index)
    {
#if VMGUARDS
            if (index < 0 || index >= EntryArgumentCapacity)
                throw new ArgumentOutOfRangeException(
                    nameof(index), index,
                    $"An entered method takes at most {EntryArgumentCapacity} arguments in registers.");
#endif

        var seen = 0;
        for (byte register = 1; register <= MaxRegister; register++)
        {
            if (!IsAllocatable(register)) continue;
            if (seen++ == index) return register;
        }

        // Unreachable. Returning register zero would hide the error.
#if VMGUARDS
        throw new ArgumentOutOfRangeException(nameof(index), index, "The register file ran out.");
#else
        throw new ArgumentOutOfRangeException(nameof(index));
#endif
    }

    /// <summary>Determines whether a register is one a program does not allocate.</summary>
    /// <param name="register">The register number to test.</param>
    /// <returns><c>true</c> when the register is reserved.</returns>
    public bool IsReserved(byte register)
    {
        return Array.IndexOf(_reserved, register) >= 0;
    }

    /// <summary>Determines whether the allocator may ever assign a value to a register.</summary>
    /// <param name="register">The register number to test.</param>
    /// <returns><c>true</c> when the register is allocatable.</returns>
    public bool IsAllocatable(byte register)
    {
        return !IsReserved(register) && register <= MaxRegister;
    }

    /// <summary>Gets the smallest allocatable register at or after a number.</summary>
    /// <param name="from">The register number to start scanning from.</param>
    /// <returns>The smallest allocatable register at or after <paramref name="from" />.</returns>
    public int NextAllocatable(int from)
    {
        var register = from;
        while (register <= MaxRegister && !IsAllocatable((byte)register)) register++;
        return register;
    }

    /// <summary>Gets the base of the first contiguous run of allocatable registers.</summary>
    /// <param name="from">The register number to start scanning from.</param>
    /// <param name="count">The number of contiguous registers the run needs.</param>
    /// <returns>The base register of the first fitting run.</returns>
    public int NextAllocatableRunStart(int from, int count)
    {
        var start = Math.Max(from, 0);
        while (start <= MaxRegister)
        {
            var clear = true;
            for (var offset = 0; clear && offset < count; offset++)
                clear = start + offset <= MaxRegister && IsAllocatable((byte)(start + offset));

            if (clear) return start;
            start++;
        }

        return start;
    }

    /// <summary>Determines whether a register is one the exception protocols work in.</summary>
    /// <param name="register">The register number to test.</param>
    /// <returns><c>true</c> when the register is one of <see cref="Protocol" />.</returns>
    public bool IsProtocol(byte register)
    {
        return Array.IndexOf(_protocol, register) >= 0;
    }

    private static byte[] PickProtocol(byte[] allocatable)
    {
        List<byte> picked = [];
        foreach (var register in allocatable)
        {
            if (register == 0) continue;

            picked.Add(register);
            if (picked.Count == ProtocolRegisterCount) break;
        }

        return [.. picked];
    }

    private static ulong Reciprocal(ulong odd)
    {
        var inverse = odd;
        for (var round = 0; round < 5; round++) inverse = unchecked(inverse * (2UL - (odd * inverse)));

        return inverse;
    }

    private static ulong Mix(ulong state, ulong seed)
    {
        return Key.Mix(state, Key.Step(seed), Key.First(seed), Key.Second(seed));
    }
}
