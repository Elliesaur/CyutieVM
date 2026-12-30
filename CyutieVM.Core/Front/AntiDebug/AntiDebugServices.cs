using System.Diagnostics.Tracing;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics.X86;

namespace CyutieVM.Core.Front.AntiDebug;

internal static class AntiDebugServices
{
    /// <summary>The hash of the name of the runtime's own event source.</summary>
    internal const long RuntimeSource = unchecked((long)0x938C16FB78119106UL);

    /// <summary>The runtime's own event source. It is <c>null</c> until created.</summary>
    internal static EventSource? Source;

    internal static Listener? Created;

    internal static unsafe long Read(long address)
    {
        return *(long*)address;
    }

    /// <summary>Continues a hash over a range of bytes.</summary>
    internal static unsafe long Hash(long address, long length, long begun)
    {
        var bytes = (byte*)address;
        var hash = (ulong)begun;
        for (var at = 0L; at < length; at++)
            hash = unchecked((hash ^ bytes[at]) * Parts.Prime);

        return unchecked((long)hash);
    }

    /// <summary>Hashes a name under a build key in the same way as the compiler.</summary>
    internal static long HashName(char[] name, long key)
    {
        var hash = (ulong)key;
        for (var at = 0; at < name.Length; at++) hash = unchecked((hash ^ (byte)name[at]) * Parts.Prime);

        return unchecked((long)hash);
    }

    /// <summary>Hashes the ranges of the integrity table as read from the file at a location.</summary>
    internal static long HashFileRanges(char[] location, long table)
    {
        var count = Read(table);
        var expected = Read(table + 8);
        var placed = Read(table + AntiDebugInjection.PlacedAt);
        if (location is null || location.Length == 0) return expected;
        if (count <= 0 || count > 14 || placed <= 0) return unchecked(expected + 1);

        try
        {
            return Parts.HashLoadedRanges(location, table, count, expected, placed);
        }
        catch (Exception)
        {
            return expected;
        }
    }

    /// <summary>Returns the address of the integrity table. Zero means the build has none.</summary>
    internal static long GetTableAddress()
    {
        return 0;
    }

    /// <summary>Returns the entry of one side of a pair. Zero means there is none.</summary>
    internal static long Entry(int index)
    {
        return 0;
    }

    internal static int Pairs()
    {
        return 0;
    }

    /// <summary>Compiles both sides of every pair and returns a bit for each pair with a side that fails.</summary>
    internal static long Prepare()
    {
        if (RuntimeInformation.ProcessArchitecture != Architecture.X64) return -1;

        var refused = 0L;
        var sides = Pairs() * 2;
        for (var index = 0; index < sides; index++)
            try
            {
                RuntimeHelpers.PrepareMethod(Handle(index));
            }
            catch (Exception)
            {
                refused |= 1L << (index / 2 & 63);
            }

        return refused;
    }

    /// <summary>Packs how twelve sides open from the given side in five bits each.</summary>
    internal static long Openings(long first)
    {
        var sides = 2L * Pairs();
        var packed = 0L;
        for (var at = 0; at < 12 && first + at < sides; at++)
            packed |= Parts.Opening(Entry((int)(first + at))) << (5 * at);

        return packed;
    }

    /// <summary>Returns the first character of each named environment variable in one byte each.</summary>
    internal static long ReadEnvironment(long key, long a, long b, long c, long d, long e, long f)
    {
        try
        {
            if (OperatingSystem.IsWindows()) return Parts.WindowsProbed(key, a, b, c, d, e, f);

            return OperatingSystem.IsLinux() ? Parts.UnixProbed(key, a, b, c, d, e, f) : 0;
        }
        catch (Exception)
        {
            return 0;
        }
    }

    /// <summary>Hashes every range listed in the integrity table.</summary>
    internal static long Fold(long table)
    {
        var count = Read(table);
        if (count <= 0 || count > 14) return unchecked(Read(table + 8) + 1);

        var image = table & ~0xFFFL;
        while ((ushort)Read(image) != 0x5A4D || (uint)Read(image + (Read(image + 0x3C) & 0xFF8)) != 0x4550)
            image -= 0x1000;

        var headers = image + (Read(image + 0x3C) & 0xFF8);
        var last = headers + 24 + (ushort)Read(headers + 20) + 40 * ((ushort)Read(headers + 6) - 1L);
        var size = (long)(uint)Read(headers + 80);
        var filed = (long)(uint)Read(last + 20) + (uint)Read(last + 16);
        var span = size < filed ? size : filed;
        if (span <= 0) return unchecked(Read(table + 8) + 1);

        var folded = unchecked((long)Parts.Basis);
        for (var entry = 0L; entry < count; entry++)
        {
            var start = (long)((ulong)(table + Read(table + 16 + 16 * entry) - image) % (ulong)span);
            var length = Read(table + 24 + 16 * entry);
            if (length > span - start) length = span - start;

            folded = Hash(image + start, length, folded);
        }

        return folded;
    }

    /// <summary>Returns a nonzero value when a debugger is attached to the process.</summary>
    internal static long CheckDebugger()
    {
        try
        {
            if (OperatingSystem.IsWindows()) return Parts.WindowsDebugged();

            return OperatingSystem.IsLinux() ? Parts.LinuxDebugged() : 0;
        }
        catch (Exception)
        {
            return 0;
        }
    }

    /// <summary>Returns one when a tracing session has the runtime's events enabled.</summary>
    internal static long CheckTracing()
    {
        try
        {
            Created ??= new Listener();
            var source = Source;

            return source is not null && source.IsEnabled() ? 1 : 0;
        }
        catch (Exception)
        {
            return 0;
        }
    }

    /// <summary>Returns one when something other than compiled code executes the module.</summary>
    internal static long CheckExecutor()
    {
        try
        {
            if (RuntimeInformation.ProcessArchitecture != Architecture.X64) return 0;
            if (!OperatingSystem.IsLinux()) return 0;

            return MeasureScan();
        }
        catch (Exception)
        {
            return 0;
        }
    }

    /// <summary>Returns one when the stack and the managed heap are in different address bands.</summary>
    internal static unsafe long CheckAddressBand()
    {
        try
        {
            if (RuntimeInformation.ProcessArchitecture != Architecture.X64) return 0;
            if (!OperatingSystem.IsLinux()) return 0;

            var here = 0L;

            return ((ulong)&here >> Parts.Band) == ((ulong)Parts.GetHeapAddress() >> Parts.Band) ? 0 : 1;
        }
        catch (Exception)
        {
            return 0;
        }
    }

    /// <summary>Returns the instruction sets the runtime reports and which of them compute correct results.</summary>
    internal static long CheckCpu(long seed)
    {
        try
        {
            return Parts.Available() | (Parts.Correct(seed) << 32);
        }
        catch (Exception)
        {
            return 0;
        }
    }

    /// <summary>Makes the call that the scan measures and returns the scan result.</summary>
    [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
    internal static long MeasureScan()
    {
        try
        {
            var entry = GetCompiledAddress();

            return entry == 0 ? 0 : Parts.Returning(Parts.FollowJumps(entry, out _));
        }
        catch (Exception)
        {
            return 0;
        }
    }

    /// <summary>Returns the address that the body of this method was compiled to.</summary>
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    internal static long GetCompiledAddress()
    {
        return 0;
    }

    internal static RuntimeMethodHandle Handle(int index)
    {
        return default;
    }

    /// <summary>Captures the runtime's own event source when the runtime creates it.</summary>
    internal sealed class Listener : EventListener
    {
        protected override void OnEventSourceCreated(EventSource eventSource)
        {
            if (Parts.Named(eventSource.Name.ToCharArray()) == RuntimeSource) Source = eventSource;
        }
    }

    internal static class Parts
    {
        /// <summary>The number of bytes read from the process status file.</summary>
        internal const int Status = 4096;

        /// <summary>The information class that returns the debug port.</summary>
        internal const int DebugPort = 7;

        /// <summary>The information class that returns the address of the process environment block.</summary>
        internal const int Basic = 0;

        /// <summary>The dynamic tag of an image's symbol string table.</summary>
        internal const long Strings = 5;

        /// <summary>The dynamic tag of an image's symbol table.</summary>
        internal const long Symbols = 6;

        /// <summary>The dynamic tag of the hash table of an image's symbol table.</summary>
        internal const long Indexed = 0x6FFFFEF5;

        /// <summary>The size in bytes of one symbol table entry.</summary>
        internal const int Symbol = 24;

        /// <summary>The maximum number of images read in one walk.</summary>
        internal const int Images = 256;

        /// <summary>The maximum number of dynamic tags read from one image.</summary>
        internal const int Tags = 128;

        /// <summary>The pseudo handle of the current process on Windows.</summary>
        internal const long Own = -1;

        /// <summary>The size in bytes of one import descriptor.</summary>
        internal const int Descriptor = 20;

        /// <summary>The maximum number of names read from one export table.</summary>
        internal const int Names = 65536;

        /// <summary>The maximum number of pages searched downward from an address inside a module.</summary>
        internal const int Pages = 4096;

        /// <summary>The number of stack values above the locals that the return address scan reads.</summary>
        internal const int Above = 32;

        /// <summary>The maximum distance into a body at which a call out of it can occur.</summary>
        internal const ulong CallDistance = 512;

        /// <summary>The number of low address bits ignored when comparing two addresses.</summary>
        internal const int Band = 46;

        /// <summary>The maximum number of bytes read from the process environment.</summary>
        internal const int Environ = 65536;

        /// <summary>The two hashes of <c>__libc_start_main</c>.</summary>
        internal const uint StartHash = 0xF63D4E2Eu;

        internal const long StartName = 0x0B13425F37820006L;

        internal const ulong Basis = 0xB005FE107BFC027DUL;

        internal const ulong Prime = 0x8784DD0700E70BF5UL;

        /// <summary>The reflected CRC-32C polynomial.</summary>
        internal const uint Crc32Poly = 0x82F63B78u;

        /// <summary>Returns a bit for each instruction set the runtime reports.</summary>
        internal static long Available()
        {
            return (Popcnt.IsSupported ? 1L : 0)
                   | (Lzcnt.IsSupported ? 2L : 0)
                   | (Bmi1.IsSupported ? 4L : 0)
                   | (Bmi2.IsSupported ? 8L : 0)
                   | (Sse42.IsSupported ? 16L : 0);
        }

        /// <summary>Returns a bit for each instruction that matches its software implementation.</summary>
        internal static long Correct(long seed)
        {
            var value = (uint)seed;
            var mask = (uint)(seed >> 32);

            return PopCountCorrect(value) | LzcntCorrect(value) | TzcntCorrect(value) | PdepCorrect(value, mask)
                   | Crc32Correct(value, mask);
        }

        internal static long PopCountCorrect(uint value)
        {
            try
            {
                if (!Popcnt.IsSupported) return 0;

                return Popcnt.PopCount(value) == CountBits(value) && Popcnt.PopCount(0) == 0 ? 1 : 0;
            }
            catch (Exception)
            {
                return 0;
            }
        }

        internal static long LzcntCorrect(uint value)
        {
            try
            {
                if (!Lzcnt.IsSupported) return 0;

                return Lzcnt.LeadingZeroCount(value) == CountLeadingZeros(value)
                       && Lzcnt.LeadingZeroCount(0) == 32
                    ? 2
                    : 0;
            }
            catch (Exception)
            {
                return 0;
            }
        }

        internal static long TzcntCorrect(uint value)
        {
            try
            {
                if (!Bmi1.IsSupported) return 0;

                return Bmi1.TrailingZeroCount(value) == CountTrailingZeros(value)
                       && Bmi1.TrailingZeroCount(0) == 32
                    ? 4
                    : 0;
            }
            catch (Exception)
            {
                return 0;
            }
        }

        internal static long PdepCorrect(uint value, uint mask)
        {
            try
            {
                if (!Bmi2.IsSupported) return 0;

                return Bmi2.ParallelBitDeposit(value, mask) == DepositBits(value, mask) ? 8 : 0;
            }
            catch (Exception)
            {
                return 0;
            }
        }

        internal static long Crc32Correct(uint start, uint value)
        {
            try
            {
                if (!Sse42.IsSupported) return 0;

                return Sse42.Crc32(start, value) == Crc32(start, value) ? 16 : 0;
            }
            catch (Exception)
            {
                return 0;
            }
        }

        internal static uint CountBits(uint value)
        {
            var count = 0u;
            for (; value != 0; value >>= 1) count += value & 1;

            return count;
        }

        internal static uint CountLeadingZeros(uint value)
        {
            var count = 0u;
            for (int bit = 31; bit >= 0 && ((value >> bit) & 1) == 0; bit--) count++;

            return count;
        }

        internal static uint CountTrailingZeros(uint value)
        {
            if (value == 0) return 32;

            var count = 0u;
            for (; (value & 1) == 0; value >>= 1) count++;

            return count;
        }

        internal static uint DepositBits(uint value, uint mask)
        {
            var put = 0u;
            int taken = 0;
            for (int bit = 0; bit < 32; bit++)
            {
                if (((mask >> bit) & 1) == 0) continue;

                put |= ((value >> taken) & 1) << bit;
                taken++;
            }

            return put;
        }

        internal static uint Crc32(uint start, uint value)
        {
            var crc = start ^ value;
            for (int step = 0; step < 32; step++)
                crc = (crc >> 1) ^ (Crc32Poly & (uint)-(int)(crc & 1));

            return crc;
        }

        internal static unsafe long GetHeapAddress()
        {
            var held = new long[4];
            fixed (long* at = held) return (long)at;
        }

        internal static long HashLoadedRanges(char[] location, long table, long count, long expected, long placed)
        {
            var file = new FileStream(
                new string(location), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1);
            try
            {
                return HashRanges(file, table, count, expected, placed);
            }
            finally
            {
                // A using statement calls IDisposable. The program's own implementations would then have to stay.
                file.Dispose();
            }
        }

        private static long HashRanges(FileStream file, long table, long count, long expected, long placed)
        {
            var buffer = new byte[1 << 16];
            var hash = Basis;
            for (var entry = 0L; entry < count; entry++)
            {
                var length = Read(table + 24 + 16 * entry);
                file.Position = placed + Read(table + 16 + 16 * entry);
                for (var done = 0L; done < length;)
                {
                    var got = file.Read(buffer, 0, (int)Math.Min(buffer.Length, length - done));
                    if (got <= 0) return unchecked(expected + 1);

                    for (var at = 0; at < got; at++) hash = unchecked((hash ^ buffer[at]) * Prime);
                    done += got;
                }
            }

            return unchecked((long)hash);
        }

        /// <summary>
        ///     Returns how one side opens with the followed jumps in the high bits and the stop class in the low two.
        /// </summary>
        internal static long Opening(long at)
        {
            if (at == 0) return 0;

            at = FollowJumps(at, out var hops);
            var first = Read(at);
            var stopped = (Jump(at, first) != 0 ? 1L : 0L) | ((first & 0xFF) == 0xCC ? 2L : 0L);

            return (hops << 2) | stopped;
        }

        /// <summary>Follows the jumps of the stub in front of a body to where the body starts.</summary>
        internal static long FollowJumps(long at, out long hops)
        {
            hops = 0;
            for (; hops < 4; hops++)
            {
                var goes = Jump(at, Read(at));
                if (goes == 0) break;

                at = goes;
            }

            return at;
        }

        /// <summary>
        ///     Returns zero when the stack above the locals has a return address in a body and one otherwise.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining | MethodImplOptions.AggressiveOptimization)]
        internal static unsafe long Returning(long body)
        {
            var here = 0L;
            var stack = (long*)&here;
            for (var step = 0; step < Above; step++)
            {
                var word = stack[step];
                if (word != body && (ulong)(word - body) < CallDistance) return 0;
            }

            return 1;
        }

        /// <summary>Returns the target of an unconditional jump at an address. Zero means there is none.</summary>
        internal static long Jump(long at, long first)
        {
            var op = (int)(first & 0xFF);
            if (op == 0xE9) return at + 5 + (int)(first >> 8);
            if (op == 0xEB) return at + 2 + (sbyte)(first >> 8);
            if (op == 0xFF && ((first >> 8) & 0xFF) == 0x25) return Read(at + 6 + (int)(first >> 16));

            // A 64-bit address moved into a register and a jump through that register.
            if (op != 0x48 && op != 0x49) return 0;

            var move = (int)((first >> 8) & 0xFF);
            if (move < 0xB8 || move > 0xBF) return 0;

            var rest = Read(at + 8);
            var then = (int)((rest >> 16) & 0xFF);
            var next = then == 0x41 ? (int)((rest >> 24) & 0xFF) : then;
            var through = then == 0x41 ? (int)((rest >> 32) & 0xFF) : (int)((rest >> 24) & 0xFF);

            return next == 0xFF && through >= 0xE0 && through <= 0xE7 ? Read(at + 2) : 0;
        }

        /// <summary>Hashes a name.</summary>
        internal static long Named(char[] name)
        {
            var hash = Parts.Basis;
            for (var at = 0; at < name.Length; at++)
                hash = unchecked((hash ^ name[at]) * Parts.Prime);

            return unchecked((long)hash);
        }

        /// <summary>
        ///     Returns the address that two hashes identify in a loaded image. It is null when no image has it.
        /// </summary>
        internal static unsafe void* Export(uint bucketed, long named)
        {
            if (OperatingSystem.IsWindows()) return InModules(named);

            return OperatingSystem.IsLinux() ? InImages(bucketed, named) : null;
        }

        /// <summary>
        ///     Returns the address that two hashes identify in a link map image. It is null when no image has it.
        /// </summary>
        internal static unsafe void* InImages(uint bucketed, long named)
        {
            var program = (long*)NativeLibrary.GetMainProgramHandle();
            if (program == null) return null;

            void* first = null;
            var walked = 0;
            for (var image = program; image != null && walked < Images; image = (long*)image[3], walked++)
                if (InSystemImage(image, bucketed, named, ref first) is var found && found != null)
                    return found;

            walked = 0;
            for (var image = (long*)program[4]; image != null && walked < Images; image = (long*)image[4], walked++)
                if (InSystemImage(image, bucketed, named, ref first) is var found && found != null)
                    return found;

            return first;
        }

        /// <summary>
        ///     Returns the address if the image is the C library and otherwise notes the first image that has it.
        /// </summary>
        internal static unsafe void* InSystemImage(long* image, uint bucketed, long named, ref void* first)
        {
            var found = InImage(image, bucketed, named);
            if (found == null) return null;

            // A preloaded library comes before the C library and may export a function of the same name.
            if (InImage(image, StartHash, StartName) != null) return found;
            if (first == null) first = found;

            return null;
        }

        /// <summary>
        ///     Returns the address that two hashes identify in one image. It is null when the image does not export it.
        /// </summary>
        internal static unsafe void* InImage(long* image, uint bucketed, long named)
        {
            var bias = image[0];
            var dynamic = (long*)image[2];
            if (dynamic == null) return null;

            long strings = 0, symbols = 0, indexed = 0;
            var read = 0;
            for (var at = dynamic; at[0] != 0 && read < Tags; at += 2, read++)
                if (at[0] == Strings) strings = at[1];
                else if (at[0] == Symbols) symbols = at[1];
                else if (at[0] == Indexed) indexed = at[1];

            if (strings == 0 || symbols == 0 || indexed == 0) return null;

            // Some loaders leave table addresses unrelocated.
            if (strings < bias) strings += bias;
            if (symbols < bias) symbols += bias;
            if (indexed < bias) indexed += bias;

            var buckets = ((uint*)indexed)[0];
            var first = ((uint*)indexed)[1];
            var bloom = ((uint*)indexed)[2];
            if (buckets == 0) return null;

            var bucket = (uint*)(indexed + 16 + (bloom * 8L));
            var chain = bucket + buckets;
            var index = bucket[bucketed % buckets];
            if (index < first) return null;

            for (var step = 0; step < Images; step++)
            {
                var link = chain[index - first];
                if (((link ^ bucketed) >> 1) == 0)
                {
                    var symbol = (byte*)(symbols + (Symbol * (long)index));
                    var place = *(uint*)symbol;
                    var section = *(ushort*)(symbol + 6);
                    var value = *(long*)(symbol + 8);
                    if (section != 0 && value != 0 && Named((byte*)(strings + place)) == named)
                        return (void*)(bias + value);
                }

                if ((link & 1) != 0) return null;

                index++;
            }

            return null;
        }

        internal static unsafe long Named(byte* text)
        {
            var hash = Parts.Basis;
            for (var at = text; *at != 0; at++)
                hash = unchecked((hash ^ *at) * Parts.Prime);

            return unchecked((long)hash);
        }

        /// <summary>
        ///     Returns the address that a hash identifies in a loaded module. It is null when no module has it.
        /// </summary>
        internal static unsafe void* InModules(long named)
        {
            var found = new long[Images];
            found[0] = (long)NativeLibrary.GetMainProgramHandle();
            if (found[0] == 0) return null;

            var count = 1;
            for (var at = 0; at < count; at++)
            {
                var module = found[at];
                if (!Headers(module, out var headers, out var span)) continue;

                var address = InExports(module, headers, span, named);
                if (address != null) return address;

                Imported(module, headers, span, found, ref count);
            }

            return null;
        }

        /// <summary>Reads a module's headers and mapped size if the headers are valid.</summary>
        internal static unsafe bool Headers(long module, out long headers, out long span)
        {
            headers = 0;
            span = 0;
            if (module == 0 || *(ushort*)module != 0x5A4D) return false;

            var placed = *(int*)(module + 0x3C);
            if (placed <= 0 || placed > 0x1000 || *(uint*)(module + placed) != 0x4550) return false;

            // Only PE32+ images are read.
            if (*(ushort*)(module + placed + 24) != 0x20B) return false;

            headers = module + placed;
            span = (long)(uint)*(uint*)(headers + 24 + 56);

            return span > 0;
        }

        /// <summary>Reads one of a module's data directories and returns whether it lies inside the module.</summary>
        internal static unsafe bool Directory(long headers, long span, int which, out long place, out long size)
        {
            place = 0;
            size = 0;
            if ((uint)*(uint*)(headers + 24 + 108) <= (uint)which) return false;

            var at = headers + 24 + 112 + (8L * which);
            place = (long)(uint)*(uint*)at;
            size = (long)(uint)*(uint*)(at + 4);

            return place > 0 && size > 0 && place + size <= span;
        }

        /// <summary>
        ///     Returns the address that a hash identifies in a module's export table. It is null when the table lacks
        ///     it.
        /// </summary>
        internal static unsafe void* InExports(long module, long headers, long span, long named)
        {
            if (!Directory(headers, span, 0, out var place, out var size)) return null;

            var table = module + place;
            var count = (long)(uint)*(uint*)(table + 24);
            var spelled = (long)(uint)*(uint*)(table + 32);
            var ordinals = (long)(uint)*(uint*)(table + 36);
            var addresses = (long)(uint)*(uint*)(table + 28);
            if (count <= 0 || count > Names) return null;
            if (spelled + (4 * count) > span || ordinals + (2 * count) > span) return null;

            for (var at = 0L; at < count; at++)
            {
                var spelling = (long)(uint)*(uint*)(module + spelled + (4 * at));
                if (spelling <= 0 || spelling >= span) continue;
                if (Named((byte*)(module + spelling)) != named) continue;

                var ordinal = *(ushort*)(module + ordinals + (2 * at));
                var address = (long)(uint)*(uint*)(module + addresses + (4L * ordinal));

                // An address inside the export table is a forwarder to another module.
                if (address <= 0 || address >= span || (address >= place && address < place + size)) return null;

                return (void*)(module + address);
            }

            return null;
        }

        /// <summary>Adds the modules that a module's imports are bound to.</summary>
        internal static unsafe void Imported(long module, long headers, long span, long[] found, ref int count)
        {
            if (!Directory(headers, span, 1, out var place, out _)) return;

            for (var at = module + place; count < found.Length; at += Descriptor)
            {
                if (at + Descriptor > module + span) return;

                var bound = (long)(uint)*(uint*)(at + 16);
                var spelling = (long)(uint)*(uint*)(at + 12);
                if (bound == 0 && spelling == 0) return;
                if (bound <= 0 || bound >= span) continue;

                // Step down from the first thunk address to find the imported module's base.
                var address = *(long*)(module + bound);
                if (address == 0) continue;

                var holder = FindModuleBase(address);
                if (holder == 0) continue;

                var known = false;
                for (var seen = 0; seen < count; seen++)
                    if (found[seen] == holder)
                        known = true;

                if (!known) found[count++] = holder;
            }
        }

        /// <summary>
        ///     Returns the base of the module that contains an address. Zero means no headers were found.
        /// </summary>
        internal static unsafe long FindModuleBase(long address)
        {
            for (var page = address & ~0xFFFL; page > 0; page -= 0x1000)
            {
                if (address - page > (long)Pages * 0x1000) return 0;

                if (Headers(page, out _, out _)) return page;
            }

            return 0;
        }

        private static long Valued(byte[] text, int held, char[] name)
        {
            var at = 0;
            while (at < held)
            {
                var ends = at;
                while (ends < held && text[ends] != 0) ends++;

                if (ends - at > name.Length && text[at + name.Length] == (byte)'=')
                {
                    var same = true;
                    for (var one = 0; one < name.Length && same; one++) same = text[at + one] == (byte)name[one];

                    if (same) return at + name.Length + 1 < ends ? text[at + name.Length + 1] : 0;
                }

                at = ends + 1;
            }

            return 0;
        }

        /// <summary>Returns the first character of each hashed name found in /proc/self/environ.</summary>
        internal static unsafe long UnixProbed(long key, long a, long b, long c, long d, long e, long f)
        {
            // open, read and close.
            var opened = (delegate* unmanaged[Cdecl]<byte*, int, int>)
                Export(0x7C9BD777u, unchecked((long)0x51F655CFC00FF5B1UL));
            var taken = (delegate* unmanaged[Cdecl]<int, byte*, IntPtr, IntPtr>)
                Export(0x7C9D4D41u, unchecked((long)0x0128977A12640673UL));
            var closed = (delegate* unmanaged[Cdecl]<int, int>)
                Export(0x0F3B9A5Bu, unchecked((long)0x072C3A09F0AD6A9BUL));
            if (opened == null || taken == null || closed == null) return 0;

            var path = "/proc/self/environ";
            var bytes = new byte[path.Length + 1];
            for (var at = 0; at < path.Length; at++) bytes[at] = (byte)path[at];

            int file;
            fixed (byte* named = bytes)
            {
                file = opened(named, 0);
            }

            if (file < 0) return 0;

            var text = new byte[Environ];
            var held = 0;
            fixed (byte* into = text)
            {
                long count;
                while (held < text.Length
                       && (count = (long)taken(file, into + held, (IntPtr)(text.Length - held))) > 0)
                    held += (int)count;
            }

            closed(file);

            return Packed(text, held, key, a, b, c, d, e, f);
        }

        /// <summary>Returns the first character of each hashed name found in the process environment.</summary>
        internal static unsafe long WindowsProbed(long key, long a, long b, long c, long d, long e, long f)
        {
            // GetEnvironmentStringsW and FreeEnvironmentStringsW.
            var taken = (delegate* unmanaged[Stdcall]<char*>)
                Export(0x4B44F97Bu, unchecked((long)0x8B8619B5F8A92967UL));
            var given = (delegate* unmanaged[Stdcall]<char*, int>)
                Export(0x38D10C3Du, unchecked((long)0xCEB8AE64BDB8A9D1UL));
            if (taken == null || given == null) return 0;

            var block = taken();
            if (block == null) return 0;

            var text = new byte[Environ];
            var held = 0;
            var at = 0;
            while (held < text.Length)
            {
                var letter = block[at];
                if (letter == 0 && block[at + 1] == 0) break;

                text[held++] = (byte)letter;
                at++;
            }

            given(block);

            return Packed(text, held, key, a, b, c, d, e, f);
        }

        private static long Packed(
            byte[] text, int held, long key, long a, long b, long c, long d, long e, long f)
        {
            var packed = 0L;
            var at = 0;
            while (at < held)
            {
                var ends = at;
                while (ends < held && text[ends] != 0) ends++;

                var equals = at;
                while (equals < ends && text[equals] != (byte)'=') equals++;

                if (equals < ends)
                {
                    var digest = Digest(text, at, equals, key);
                    var slot = digest == a ? 0
                        : digest == b ? 1
                        : digest == c ? 2
                        : digest == d ? 3
                        : digest == e ? 4
                        : digest == f ? 5
                        : -1;

                    if (slot >= 0)
                        packed |= (equals + 1 < ends ? (long)text[equals + 1] : 0L) << (8 * slot);
                }

                at = ends + 1;
            }

            return packed;
        }

        // Windows variable names ignore case.
        private static long Digest(byte[] text, int from, int to, long key)
        {
            var hash = (ulong)key;
            for (var at = from; at < to; at++)
            {
                var letter = (ulong)text[at];
                if (letter is >= 'a' and <= 'z') letter -= 'a' - 'A';

                hash = unchecked((hash ^ letter) * Prime);
            }

            return unchecked((long)hash);
        }

        internal static unsafe long LinuxDebugged()
        {
            // open, read and close.
            var opened = (delegate* unmanaged[Cdecl]<byte*, int, int>)
                Export(0x7C9BD777u, unchecked((long)0x51F655CFC00FF5B1UL));
            var taken = (delegate* unmanaged[Cdecl]<int, byte*, IntPtr, IntPtr>)
                Export(0x7C9D4D41u, unchecked((long)0x0128977A12640673UL));
            var closed = (delegate* unmanaged[Cdecl]<int, int>)
                Export(0x0F3B9A5Bu, unchecked((long)0x072C3A09F0AD6A9BUL));
            if (opened == null || taken == null || closed == null) return 0;

            var path = "/proc/self/status";
            var bytes = new byte[path.Length + 1];
            for (var at = 0; at < path.Length; at++) bytes[at] = (byte)path[at];

            int file;
            fixed (byte* named = bytes)
            {
                file = opened(named, 0);
            }

            if (file < 0) return 0;

            var text = new byte[Status];
            long count;
            fixed (byte* into = text)
            {
                count = (long)taken(file, into, (IntPtr)text.Length);
            }

            closed(file);

            return count > 0 ? TracerLine(text, (int)count) : 0;
        }

        internal static unsafe long WindowsDebugged()
        {
            // NtQueryInformationProcess.
            var query = (delegate* unmanaged[Stdcall]<IntPtr, int, IntPtr*, int, int*, int>)
                Export(0xD034FC62u, unchecked((long)0x8AA21EFC19DC686AUL));
            if (query == null) return 0;

            var process = (IntPtr)Own;
            var port = new IntPtr[1];
            var returned = 0;
            fixed (IntPtr* held = port)
            {
                if (query(process, DebugPort, held, IntPtr.Size, &returned) == 0 && port[0] != IntPtr.Zero)
                    return (long)port[0];
            }

            var basic = new IntPtr[6];
            fixed (IntPtr* held = basic)
            {
                if (query(process, Basic, held, basic.Length * IntPtr.Size, &returned) != 0) return 0;
            }

            // The second value is the PEB address. The third byte of the PEB is the BeingDebugged flag.
            return basic[1] == IntPtr.Zero ? 0 : *((byte*)basic[1].ToPointer() + 2);
        }

        /// <summary>Returns the number on the TracerPid line of a process status. Zero means there is none.</summary>
        internal static long TracerLine(byte[] text, int length)
        {
            var key = "TracerPid:";
            for (var at = 0; at + key.Length < length; at++)
            {
                var matched = 0;
                while (matched < key.Length && text[at + matched] == key[matched]) matched++;
                if (matched < key.Length) continue;

                var digit = at + key.Length;
                while (digit < length && (text[digit] == ' ' || text[digit] == '\t')) digit++;

                var value = 0L;
                for (; digit < length && text[digit] >= '0' && text[digit] <= '9'; digit++)
                    value = value * 10 + (text[digit] - '0');

                return value;
            }

            return 0;
        }
    }
}
