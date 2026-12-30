using System.Reflection;
using System.Runtime.CompilerServices;

namespace CyutieVM.Core.Vm;

public static unsafe partial class RuntimeWatch
{
    /// <summary>The number of instructions of a method that are looked at.</summary>
    private const int MostSteps = 32;

    /// <summary>One look at a method in this many reads all of its instructions.</summary>
    private const int WholeOneIn = 16;

    /// <summary>The number of remembered addresses. It must be a power of two.</summary>
    private const int KnownPlaces = 1 << 12;

    /// <summary>The most stubs of one kind that can lie in front of a method.</summary>
    private const int MostStubs = 2;

    /// <summary>The first operand byte that refers only to registers.</summary>
    private const int Registers = 0xC0;

    /// <summary>The operand of a jump to the address that a cell near it holds.</summary>
    private const int ThroughCell = 0x25;

    /// <summary>The operand of a call of the address that a cell near it holds.</summary>
    private const int CallOfCell = 0x15;

    /// <summary>The operand of a jump to the address a call returned.</summary>
    private const int ToReturned = 0xE0;

    /// <summary>The most instructions that a helper of the runtime has.</summary>
    private const int MostHelperSteps = 128;

    /// <summary>The byte that makes an operand relative to the stack pointer.</summary>
    private const int AtStack = 0x24;

    /// <summary>The alignment of the stack in bytes at a call.</summary>
    private const int StackUnit = 16;

    /// <summary>The number of words in the runtime's record of compiled code that can name its method.</summary>
    private const int Described = 6;

    /// <summary>How far a jump inside a method goes at most.</summary>
    private const long Close = 1 << 20;

    /// <summary>
    ///     The two instructions of a stub that loads an address and jumps there. The last constant is the offset of the
    ///     jump.
    /// </summary>
    private const int LoadsAddress = 0xB848;
    private const int JumpsThere = 0xE0FF;
    private const int JumpsAt = 10;

    private static long[]? _framework;

    private static int _looks;

    /// <summary>A cache of accepted call targets that is indexed by address.</summary>
    private static long[]? _known;

    /// <summary>The same for calls that go through a cell.</summary>
    private static long[]? _reached;

    private static ulong Leaves(RuntimeMethodHandle method)
    {
        var code = FindCode(method.GetFunctionPointer(), 0);

        return code != 0 && IsLeft(code) ? 1UL : 0;
    }

    private static ulong Changed(RuntimeMethodHandle method)
    {
        var code = FindCode(method.GetFunctionPointer(), method.Value);
        if (code == 0) return 0;
        if (IsLeft(code)) return 1;

        var parts = FindParts(code, method);

        if (parts == 0 || !OpensAsDescribed(code, parts)) return 1;

        var isWhole = Interlocked.Increment(ref _looks) % WholeOneIn == 0;

        return GoesAway(code, parts, isWhole ? int.MaxValue : MostSteps) ? 1UL : 0UL;
    }

    /// <summary>
    ///     Determines whether the first instructions of code go anywhere but on in the same method or back to its
    ///     caller.
    /// </summary>
    /// <param name="at">The address of the code of a method that does not end with a call.</param>
    public static bool IsLeft(nint at)
    {
        var start = at;
        var before = MachineCode.Unwritten;
        nint named = 0;
        long held = 0;
        long ahead = 0;
        var isMoved = false;
        for (var step = 0; step < MostSteps; step++)
        {
            var read = MachineCode.Read(at);
            if (read == MachineCode.Unwritten) return true;

            var next = at + MachineCode.SizeOf(read);
            var operand = MachineCode.OperandOf(read);
            var operation = MachineCode.OperationOf(read);
            switch (operation)
            {
                case 0xE8 or 0xFF when IsCall(read):
                    // The compiler keeps the stack aligned at every call except a call of a helper that calls nothing.
                    // The stack also contains the return address.
                    var called = TargetOf(read, next);
                    var isWhole = isMoved || ahead != 0 || held % StackUnit == sizeof(long);
                    if (!isWhole && (called == 0 || !Returns(called))) return true;
                    if (called != 0 && DropsCaller(called)) return true;
                    break;
                case 0xE9 or 0xEB:
                    var far = operation == 0xE9 ? *(int*)(next - 4) : *(sbyte*)(next - 1);
                    if (!IsClose(far)) return true;

                    next += far;
                    break;
                case >= MachineCode.Second + 0x80 and < MachineCode.Second + 0x90:
                    if (!IsClose(*(int*)(next - 4))) return true;
                    break;
                case 0xC2 or 0xC3:
                    return isMoved ? held > 0 : held != 0;
                case 0xCC:
                    return !IsCall(before);
                case 0xFF when (operand & 0x30) == 0x20:
                    // A loop continues in optimized code at the address that the preceding call returned.
                    if (operand == ToReturned && IsCall(before)) return false;

                    // A switch computes its jump target from an address inside the method.
                    var isTable = operand >= 0xC0 && MachineCode.OperationOf(before) is 0x01 or 0x03;

                    return !isTable || !IsClose(named - start);
                case 0x8D when (operand & 0xC7) == 0x05:
                    named = next + *(int*)(next - 4);
                    break;
                case 0x87 or 0x89 or 0xC7 when WritesCaller(read, next, held):
                    return true;
                case 0x8B or 0x8D when SetsStack(read) && ahead == 0:
                    // A method that allocates stack space while it runs unwinds through another register. It only takes
                    // from the stack after that.
                    isMoved = true;
                    held = 0;
                    break;
            }

            held += HeldBy(read, next, ref ahead);
            before = read;
            at = next;
        }

        return false;
    }

    /// <summary>
    ///     Determines whether a method has an instruction that goes where the compiler never sends one. The method must
    ///     not end with a call.
    /// </summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private static bool GoesAway(nint code, nint parts, int most)
    {
        var end = StartOf(code, parts) + *(int*)(parts + 8);
        var before = MachineCode.Unwritten;
        for (var at = code; at < end && most > 0; most--)
        {
            var read = MachineCode.Read(at);
            if (read == MachineCode.Unwritten) return true;

            at += MachineCode.SizeOf(read);
            var operation = MachineCode.OperationOf(read);
            switch (operation)
            {
                case 0xE9 or >= MachineCode.Second + 0x80 and < MachineCode.Second + 0x90
                    when !IsWithin(at + *(int*)(at - sizeof(int)), code, end):
                case >= 0x70 and < 0x80 or >= 0xE0 and <= 0xE3 or 0xEB
                    when !IsWithin(at + *(sbyte*)(at - 1), code, end):
                case 0xE8 when !IsKnown(at + *(int*)(at - sizeof(int)), code, parts, true):
                case 0xFF when MachineCode.OperandOf(read) == CallOfCell
                               && !IsKnown(*(nint*)(at + *(int*)(at - sizeof(int))), code, parts, false):
                case 0xCC when !IsLast(before):
                case 0xC2 or 0xC3 when IsPush(before):
                    return true;
                case 0xFF when (MachineCode.OperandOf(read) & 0x30) == 0x20:
                    // Only the jump of a switch table and a jump to the address a call just returned are allowed.
                    var operand = MachineCode.OperandOf(read);
                    var isTable = operand >= 0xC0 && MachineCode.OperationOf(before) is 0x01 or 0x03;
                    if (!isTable && (operand != ToReturned || !IsCall(before))) return true;
                    break;
            }

            before = read;
        }

        return false;
    }

    // The compiler pads with unreachable traps after an instruction that never falls through. A call may be one that
    // does not return.
    private static bool IsLast(int read)
    {
        return IsCall(read) || MachineCode.OperationOf(read) is 0xC2 or 0xC3 or 0xCC or 0xE9 or 0xEB
                            || (MachineCode.OperationOf(read) == 0xFF && (MachineCode.OperandOf(read) & 0x30) == 0x20);
    }

    private static bool IsWithin(nint at, nint code, nint end)
    {
        return at >= code && at < end;
    }

    private static bool IsPush(int read)
    {
        return MachineCode.OperationOf(read) is >= 0x50 and < 0x58 or 0x68 or 0x6A
               || (MachineCode.OperationOf(read) == 0xFF && (MachineCode.OperandOf(read) & 0x38) == 0x30);
    }

    // A call goes straight to a method only if the runtime will not compile it again. Other calls go through a cell or
    // a stub with the current address of the method.
    private static bool IsKnown(nint called, nint code, nint parts, bool isDirect)
    {
        // Results are cached because the last check is slow and most calls go to a few methods.
        var known = isDirect ? _known ??= new long[KnownPlaces] : _reached ??= new long[KnownPlaces];
        var place = (int)((called >> 4) & (KnownPlaces - 1));
        if (Volatile.Read(ref known[place]) == called) return true;

        var isKnown = IsPart(called, code, parts) || IsUncompiled(called);
        if (!isKnown)
        {
            var reached = FindCode(PassStub(called), 0);
            isKnown = reached == 0 || IsFramework(reached) || Returns(reached);
            if (!isKnown)
            {
                var name = NameOf(reached, parts - sizeof(long) - *(nint*)(code - sizeof(long)));
                isKnown = isDirect && reached == called ? IsCoreLibrary(name) : name > 0;
            }

            isKnown = isKnown || IsInFile(reached, isDirect);
        }

        if (isKnown) Volatile.Write(ref known[place], called);

        return isKnown;
    }

    // The runtime calls a method it has not compiled yet through the second instruction of its stub.
    private static bool IsUncompiled(nint called)
    {
        const int LoadsName = 0x158B4C;
        const int JumpAt = 7;
        const int CompilesAt = 10;

        return (*(int*)called & 0xFFFFFF) == LoadsName && IsStubJump(called, JumpAt, CompilesAt);
    }

    // Returns the handle of the method the runtime compiled to an address or zero if it compiled none there.
    private static long NameOf(nint code, nint nameAt)
    {
        try
        {
            // The memory is read through the system because foreign code can have anything in front of it.
            using var memory = new ProcessMemory();
            var described = ReadWord(memory, code - sizeof(long));
            if (described <= 0) return 0;

            // The name is followed by the part count and the offset of the first part from the start of the heap. The
            // heap starts with a jump into the runtime.
            var first = ReadWord(memory, described + nameAt + sizeof(long));

            return IsHeapStart(memory, code - (first >> 32)) ? ReadWord(memory, described + nameAt) : 0;
        }
        catch (IOException)
        {
            return 0;
        }
    }

    // The runtime also recompiles helpers of the core library and then calls them at their new address.
    private static bool IsCoreLibrary(long name)
    {
        try
        {
            return name > 0 && MethodBase.GetMethodFromHandle(RuntimeMethodHandle.FromIntPtr((nint)name))?.Module
                == typeof(object).Module;
        }
        catch (ArgumentException)
        {
            // The handle alone does not identify a method of a generic type.
            return true;
        }
    }

    // The first code of every heap loads the address of a function of the runtime and jumps there.
    private static bool IsHeapStart(ProcessMemory memory, long at)
    {
        return (ReadWord(memory, at) & 0xFFFF) == LoadsAddress
               && (ReadWord(memory, at + JumpsAt) & 0xFFFF) == JumpsThere;
    }

    // The runtime puts such a stub in front of code that is too far away for a call. Use this only for call targets
    // because a method that starts this way was written over.
    private static nint PassStub(nint at)
    {
        return *(ushort*)at == LoadsAddress && *(ushort*)(at + JumpsAt) == JumpsThere
            ? *(nint*)(at + sizeof(short))
            : at;
    }

    private static long ReadWord(ProcessMemory memory, long at)
    {
        var held = new byte[sizeof(long)];
        if (at <= 0 || memory.Read(held, at) != held.Length) throw new IOException();

        return BitConverter.ToInt64(held, 0);
    }

    // Returns where a call goes if it encodes its target or the address of its target. Returns zero for any other call
    // and for an uncompiled method.
    private static nint TargetOf(int read, nint next)
    {
        var distance = MachineCode.SizeOf(read) > sizeof(int) ? *(int*)(next - sizeof(int)) : 0;
        if (MachineCode.OperationOf(read) == 0xE8) return FindCode(PassStub(next + distance), 0);

        if ((MachineCode.OperandOf(read) & 0xC7) != 0x05) return 0;

        var target = *(nint*)(next + distance);

        return target == 0 ? 0 : FindCode(PassStub(target), 0);
    }

    /// <summary>Determines whether called code removes or overwrites its return address.</summary>
    private static bool DropsCaller(nint at)
    {
        long held = 0;
        for (var step = 0; step < MostSteps; step++)
        {
            // Not all code of the runtime was written by a compiler.
            var read = MachineCode.Read(at);
            if (read == MachineCode.Unwritten || SetsStack(read)) return false;

            var next = at + MachineCode.SizeOf(read);
            if (WritesCaller(read, next, held)) return true;

            held += HeldBy(read, next);
            if (held < 0) return true;

            switch (MachineCode.OperationOf(read))
            {
                case 0xC2 or 0xC3 or 0xCC or 0xE9:
                case 0xFF when (MachineCode.OperandOf(read) & 0x30) == 0x20:
                    return false;
                case 0xEB:
                    next += *(sbyte*)(next - 1);
                    break;
            }

            at = next;
        }

        return false;
    }

    /// <summary>
    ///     Determines whether code is like the runtime's helpers that store a reference. Such a helper calls nothing,
    ///     pushes nothing, always returns and stores its arguments before it changes any register.
    /// </summary>
    private static bool Returns(nint at)
    {
        var furthest = at;
        var before = MachineCode.Unwritten;
        var isUntouched = true;
        for (var step = 0; step < MostHelperSteps; step++)
        {
            var read = MachineCode.Read(at);
            if (read == MachineCode.Unwritten || SetsStack(read)) return false;

            var next = at + MachineCode.SizeOf(read);
            if (HeldBy(read, next) != 0) return false;

            switch (MachineCode.OperationOf(read))
            {
                case 0xC3:
                    if (next > furthest) return true;
                    break;
                case 0xFF:
                    // One helper jumps to another helper when the target is in the garbage collector's memory.
                    if (MachineCode.OperandOf(read) != ThroughCell || !StoresFirst(TargetOf(at))) return false;
                    if (next > furthest) return true;
                    break;
                case >= 0x70 and < 0x80 or 0xEB:
                    if (*(sbyte*)(next - 1) < 0) return false;

                    furthest = Math.Max(furthest, next + *(sbyte*)(next - 1));
                    break;
                case >= MachineCode.Second + 0x80 and < MachineCode.Second + 0x90:
                    if (*(int*)(next - sizeof(int)) < 0) return false;

                    furthest = Math.Max(furthest, next + *(int*)(next - sizeof(int)));
                    break;
                case 0x89 when MachineCode.OperandOf(read) < Registers:
                    if (!isUntouched || !StoresGiven(read, before)) return false;
                    break;
                default:
                    if (!IsOfHelper(read)) return false;

                    // A helper may first load the value to store or the bounds of the collector's memory.
                    isUntouched &= IsTest(read) || LoadsGiven(read) || LoadsPlace(read);
                    break;
            }

            before = read;
            at = next;
        }

        return false;
    }

    // The two parameter registers differ between Windows and Linux. The helper that copies a reference uses the Linux
    // registers on every system.
    private static bool StoresGiven(int read, int before)
    {
        const int OnLinux = 0x37;
        const int OnWindows = 0x11;
        const int Loaded = 0x0F;
        if ((MachineCode.ExtensionOf(read) & 5) != 0) return false;

        return MachineCode.OperandOf(read) is OnLinux or OnWindows
               || (MachineCode.OperandOf(read) == Loaded && LoadsGiven(before));
    }

    private static bool LoadsGiven(int read)
    {
        return MachineCode.OperationOf(read) == 0x8B && MachineCode.OperandOf(read) == 0x0E
                                                     && (MachineCode.ExtensionOf(read) & 5) == 0;
    }

    // The address of a cell goes to the one register that the caller puts nothing in.
    private static bool LoadsPlace(int read)
    {
        return MachineCode.OperationOf(read) == 0x8D && MachineCode.OperandOf(read) == 0x05
                                                     && (MachineCode.ExtensionOf(read) & 4) == 0;
    }

    private static bool StoresFirst(nint at)
    {
        if (at == 0) return false;

        var read = MachineCode.Read(at);

        return MachineCode.OperationOf(read) == 0x89 && MachineCode.OperandOf(read) < Registers
                                                     && StoresGiven(read, MachineCode.Unwritten) && Returns(at);
    }

    private static bool IsTest(int read)
    {
        return MachineCode.OperationOf(read) is >= 0x38 and < 0x3E or 0x84 or 0x85 or 0x90 or MachineCode.Second + 0x1F
               || (MachineCode.OperationOf(read) is 0x80 or 0x81 or 0x83
                   && (MachineCode.OperandOf(read) & 0x38) == 0x38);
    }

    // Matches the other instructions of the helpers. They record the store in tables of the garbage collector.
    private static bool IsOfHelper(int read)
    {
        var operand = MachineCode.OperandOf(read);
        switch (MachineCode.OperationOf(read))
        {
            case 0x01 or 0x09 or 0x21 or 0x29 or 0x31 or 0x89 or 0xC0 or 0xC1 or 0xD0 or 0xD1 or 0xD2 or 0xD3:
                return operand >= Registers;
            case 0x80 or 0x81 or 0x83:
                return operand >= Registers || (operand & 0x38) == 0x38;
            case 0x03 or 0x08 or 0x0B or 0x23 or 0x2B or 0x33 or 0x38 or 0x39 or 0x3A or 0x3B or 0x3C or 0x3D or 0x84
                or 0x85 or 0x8A or 0x8B or 0x8D or 0x90 or 0xC6 or 0xF6 or 0xF7:
            case >= 0xB0 and < 0xC0:
            case MachineCode.Second + 0x1F or MachineCode.Second + 0xB6 or MachineCode.Second + 0xB7:
                return true;
            default:
                return false;
        }
    }

    private static bool IsFramework(nint at)
    {
        var ranges = _framework ??= ReadFramework();
        for (var one = 0; one < ranges.Length; one += 2)
            if (at >= ranges[one] && at < ranges[one + 1])
                return true;

        return false;
    }

    // The start and end of each executable piece of memory from a file next to the core library.
    private static long[] ReadFramework()
    {
        var folder = FrameworkFolder();
        var maps = new ProcessMaps();
        List<long> ranges = [];
        for (var piece = 0; piece < maps.Count; piece++)
        {
            if (!maps.Allows(piece, 'x') || !ProcessMaps.IsIn(maps.NameOf(piece), folder)) continue;

            ranges.Add(maps.StartOf(piece));
            ranges.Add(maps.EndOf(piece));
        }

        return ranges.ToArray();
    }

    // The map is read again because more of the framework may have been loaded. The compiler puts calls of native
    // library functions right into methods. Writes into the memory of a file are found elsewhere.
    private static bool IsInFile(nint at, bool isFramework)
    {
        var name = new ProcessMaps().NameAtAddress(at);

        return isFramework ? ProcessMaps.IsIn(name, FrameworkFolder()) : ProcessMaps.IsOnDisk(name);
    }

    // A single file program reports no assembly location and contains the framework itself.
    private static string FrameworkFolder()
    {
        var folder = Path.GetDirectoryName(typeof(object).Assembly.Location);

        return string.IsNullOrEmpty(folder)
            ? Path.GetPathRoot(Environment.ProcessPath) ?? string.Empty
            : folder + Path.DirectorySeparatorChar;
    }

    // A method with a large frame first computes its end and has the runtime touch every page up to there. It moves the
    // stack only after that.
    private static long HeldBy(int read, nint next, ref long ahead)
    {
        const int EndsAt = 0x9C;
        const int MovesTo = 0xE3;
        var operation = MachineCode.OperationOf(read);
        var operand = MachineCode.OperandOf(read);
        var extension = MachineCode.ExtensionOf(read);
        if (operation == 0x8D && operand == EndsAt && (extension & 4) != 0
            && *(byte*)(next - sizeof(int) - 1) == AtStack)
            ahead = -*(int*)(next - sizeof(int));

        if (operation != 0x8B || operand != MovesTo || (extension & 1) == 0) return HeldBy(read, next);

        var held = ahead;
        ahead = 0;

        return held;
    }

    // Returns how many bytes an instruction puts on the stack.
    private static long HeldBy(int read, nint next)
    {
        var operand = MachineCode.OperandOf(read);
        switch (MachineCode.OperationOf(read))
        {
            case >= 0x50 and < 0x58 or 0x68 or 0x6A:
            case 0xFF when (operand & 0x38) == 0x30:
                return sizeof(long);
            case >= 0x58 and < 0x60:
                return -sizeof(long);
            case 0x81 or 0x83 when operand is 0xEC or 0xC4 && (MachineCode.ExtensionOf(read) & 1) == 0:
                long size = MachineCode.OperationOf(read) == 0x81
                    ? *(int*)(next - 4)
                    : *(sbyte*)(next - 1);

                return operand == 0xEC ? size : -size;
            case 0x8D when operand is 0x64 or 0xA4 && MovesStack(read, next):
                return operand == 0x64 ? -*(sbyte*)(next - 1) : -*(int*)(next - sizeof(int));
            default:
                return 0;
        }
    }

    // Determines whether an instruction moves the stack pointer anywhere but a fixed distance from where it was.
    private static bool SetsStack(int read)
    {
        if (MachineCode.OperationOf(read) is not (0x8B or 0x8D)) return false;
        if ((MachineCode.OperandOf(read) & 0x38) != 0x20 || (MachineCode.ExtensionOf(read) & 4) != 0) return false;

        return MachineCode.OperationOf(read) == 0x8B || MachineCode.OperandOf(read) is not (0x24 or 0x64 or 0xA4);
    }

    private static bool MovesStack(int read, nint next)
    {
        var distance = MachineCode.OperandOf(read) == 0x64 ? sizeof(byte) : sizeof(int);

        return (MachineCode.ExtensionOf(read) & 5) == 0 && *(byte*)(next - distance - 1) == AtStack;
    }

    // The address of the caller lies right above what the method holds on the stack.
    private static bool WritesCaller(int read, nint next, long held)
    {
        if (MachineCode.OperationOf(read) is not (0x87 or 0x89 or 0xC7)) return false;

        var constant = MachineCode.OperationOf(read) == 0xC7 ? sizeof(int) : 0;
        var operand = MachineCode.OperandOf(read);
        if ((operand & 7) != 4 || (MachineCode.ExtensionOf(read) & 1) != 0) return false;

        return (operand >> 6) switch
        {
            0 => held == 0 && *(byte*)(next - constant - 1) == AtStack,
            1 => *(byte*)(next - constant - 2) == AtStack
                 && *(sbyte*)(next - constant - 1) == held,
            _ => false
        };
    }

    /// <summary>
    ///     Returns the compiled code address of a method or zero while it has none. A name of 0 accepts the stubs of
    ///     any method.
    /// </summary>
    private static nint FindCode(nint at, nint name)
    {
        // The runtime reaches a method through a second stub like the first while it counts the calls.
        for (var stub = 0; stub < MostStubs && IsStubJump(at, 0, 0); stub++)
        {
            if (name != 0 && *(nint*)(at + 6 + *(int*)(at + 2) + sizeof(long)) != name) return at;

            // A stub points at its own second instruction until the method is compiled.
            var target = TargetOf(at);
            if (target == at + 6) return 0;

            at = target;
        }

        if ((*(int*)at & 0xFFFFFF) == 0x158B4C && IsStubJump(at, 7, sizeof(long))) at = TargetOf(at + 7);

        // The last one counts the calls of a method that may still be compiled again.
        const long Counting = 0x067408FF66;
        if ((*(int*)at & 0xFFFFFF) == 0x058B48 && (*(long*)(at + 7) & 0xFFFFFFFFFF) == Counting
            && IsStubJump(at, 12, sizeof(long)))
            at = TargetOf(at + 12);

        return at;
    }

    // A stub keeps its data whole pages behind itself. A jump written over code cannot do that.
    private static bool IsStubJump(nint stub, int jump, int place)
    {
        return (*(int*)(stub + jump) & 0xFFFF) == 0x25FF
               && ((jump + 6 + *(int*)(stub + jump + 2) - place) & 0xFFF) == 0;
    }

    private static nint TargetOf(nint jump)
    {
        return *(nint*)(jump + 6 + *(int*)(jump + 2));
    }

    // The word in front of compiled code points to its description. The parts of the code follow the method handle
    // there. Returns where the parts are or zero for the code of another method.
    private static nint FindParts(nint code, RuntimeMethodHandle method)
    {
        var described = *(nint*)(code - sizeof(long));
        if (described == 0) return 0;

        for (var at = 0; at < Described; at++)
            if (*(nint*)(described + at * sizeof(long)) == method.Value)
                return described + (at + 1) * sizeof(long);

        return 0;
    }

    // Checks the stack changes of the first instructions against the unwind data of the runtime.
    internal static bool OpensAsDescribed(nint code, nint parts)
    {
        var changes = StartOf(code, parts) + *(int*)(parts + 12);
        var left = 2 * *(byte*)(changes + 2);
        changes += 4;

        // The last change comes first.
        long held = -1;
        for (var at = 0; at < left;)
        {
            var end = *(byte*)(changes + at);
            var change = *(byte*)(changes + at + 1);
            at += 2;

            var after = HeldAt(code, end);
            if (after < 0 || (held >= 0 && after != held)) return false;

            held = after - ChangeOf(change, changes, ref at);
        }

        return left == 0 || held == 0;
    }

    // Part addresses are relative to a base. The first part is the code itself and gives that base.
    private static nint StartOf(nint code, nint parts)
    {
        return code - *(int*)(parts + 4);
    }

    // A finally block is a separate part that the method calls.
    private static bool IsPart(nint at, nint code, nint parts)
    {
        const int PartSize = 3 * sizeof(int);
        for (var part = 1; part < *(int*)parts; part++)
            if (StartOf(code, parts) + *(int*)(parts + 4 + part * PartSize) == at)
                return true;

        return false;
    }

    // Returns how much is on the stack after the instruction that ends at a distance. Returns a negative number if no
    // instruction ends there.
    private static long HeldAt(nint code, int distance)
    {
        long held = 0;
        long ahead = 0;
        for (var at = code; at < code + distance;)
        {
            var read = MachineCode.Read(at);
            if (read == MachineCode.Unwritten) return -1;

            at += MachineCode.SizeOf(read);
            if (IsCall(read) && (ahead == 0 || !IsFramework(TargetOf(read, at)))) return -1;

            held += HeldBy(read, at, ref ahead);
            if (at == code + distance) return held;
        }

        return -1;
    }

    // The low half of the byte is the kind of change and the high half is its size if that is small.
    private static long ChangeOf(int change, nint changes, ref int at)
    {
        const int Pushes = 0;
        const int TakesMuch = 1;
        const int TakesLittle = 2;
        const int Keeps = 4;
        const int KeepsFar = 5;
        const int KeepsWide = 8;
        const int KeepsWideFar = 9;
        const int StartsFrameFar = 11;
        var small = change >> 4;
        switch (change & 0x0F)
        {
            case Pushes:
                return sizeof(long);
            case TakesLittle:
                return (small + 1) * sizeof(long);
            case TakesMuch when small == 0:
                at += sizeof(short);

                return (long)*(ushort*)(changes + at - sizeof(short)) * sizeof(long);
            case TakesMuch:
                at += sizeof(int);

                return *(int*)(changes + at - sizeof(int));
            case Keeps or KeepsWide:
                // These save a register into space that is already allocated and the following slots say where. Windows
                // requires a method to preserve some floating point registers.
                at += sizeof(short);

                return 0;
            case KeepsFar or KeepsWideFar or StartsFrameFar:
                // Only Linux has StartsFrameFar. It is for a frame that starts far from the end of the stack.
                at += sizeof(int);

                return 0;
            default:
                return 0;
        }
    }

    private static bool IsCall(int read)
    {
        return MachineCode.OperationOf(read) is 0xE8
               || (MachineCode.OperationOf(read) is 0xFF && (MachineCode.OperandOf(read) & 0x38) == 0x10);
    }

    private static bool IsClose(long distance)
    {
        return distance is > -Close and < Close;
    }
}
