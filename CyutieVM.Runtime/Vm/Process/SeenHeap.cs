using System.Collections;
using System.Runtime.InteropServices;

namespace CyutieVM.Core.Vm;

/// <summary>
///     Remembers what one heap of compiled code held. The runtime writes each method once from the start of the heap
///     onwards and then marks it. It later changes only the stubs between methods.
/// </summary>
public sealed class SeenHeap
{
    private const int Block = 1 << 14;

    /// <summary>
    ///     The first number in front of code that is no kind of stub. In front of a method is the address of its
    ///     record.
    /// </summary>
    private const int Kinds = 16;

    /// <summary>The bytes of code per mark, the marks per word and the bits per mark.</summary>
    private const int Marked = 32;
    private const int Marks = 8;
    private const int Bits = 4;
    private const uint Mark = 15;

    /// <summary>The words of code covered by one word of marks.</summary>
    private const int Covered = Marked * Marks / sizeof(int);

    /// <summary>The unit in which a mark says where code starts.</summary>
    private const int Step = 4;

    /// <summary>
    ///     The number of words read from the record of a method. One of them holds the part count and the offset of the
    ///     first part from the heap start.
    /// </summary>
    private const int Recorded = 6;

    /// <summary>
    ///     The number of waits for the runtime to mark a method it has written and the milliseconds between them.
    /// </summary>
    private const int Waits = 200;
    private const int Pause = 5;

    /// <summary>A random mask over the stored words. It stops a search for the code from finding this copy.</summary>
    private readonly int[] _cover = new int[Block];
    private readonly BitArray _covers;

    /// <summary>
    ///     The positions of the changed words. Words where only zero bytes changed are listed separately.
    /// </summary>
    private readonly List<int> _changed = [];
    private readonly List<int> _filled = [];

    private int[] _words = [];

    /// <summary>The marks from right before the words were read.</summary>
    private uint[] _marks = [];

    /// <summary>Initializes a heap of which nothing was seen yet.</summary>
    public SeenHeap()
    {
        Random.Shared.NextBytes(MemoryMarshal.AsBytes(_cover.AsSpan()));
        _covers = new BitArray(_cover);
    }

    /// <summary>Gets how many words were seen.</summary>
    public int Count { get; private set; }

    /// <summary>
    ///     Determines whether a previously seen method or finished memory around one has changed. It also remembers
    ///     what the heap holds now.
    /// </summary>
    /// <param name="memory">The memory of the process.</param>
    /// <param name="start">Where the heap starts.</param>
    /// <param name="end">Where the next code will be.</param>
    /// <param name="marks">Where the runtime marks what code starts where.</param>
    public bool IsWrittenOver(ProcessMemory memory, long start, long end, long marks)
    {
        var count = (int)((end - start) / sizeof(int));
        if (count > _words.Length) Array.Resize(ref _words, Math.Max(count, 2 * _words.Length));

        // What is marked before the words are read was written in full by then.
        var before = _marks;
        if (ReadMarks(memory, marks, count) is not { } marked) return false;

        // The framework compares whole blocks and only differing words are visited one by one. A loop over every word
        // would take seconds in an engine that runs inside another one.
        _changed.Clear();
        _filled.Clear();
        var block = new int[Block];
        for (var at = 0; at < count; at += Block)
        {
            var length = Math.Min(Block, count - at);
            var bytes = MemoryMarshal.AsBytes(block.AsSpan(0, length));

            // The runtime freed the heap meanwhile.
            if (!Fill(memory, bytes, start + (long)at * sizeof(int))) return false;

            new BitArray(block).Xor(_covers).CopyTo(block, 0);
            Compare(block, at, Math.Min(length, Count - at));
            block.AsSpan(0, length).CopyTo(_words.AsSpan(at));
        }

        // If most of it changed, the runtime replaced the heap with a new one.
        if (_changed.Count > Math.Min(count, Count) / 2)
        {
            _marks = marked;
            Count = count;

            return false;
        }

        // Another thread may have listed the heap later and looked sooner. Nothing was read past this end now and the
        // marks there stay those of that look.
        var read = count / Covered;
        _marks = count < Count ? [.. marked.AsSpan(0, read), .. before.AsSpan(read)] : marked;
        Count = Math.Max(Count, count);

        return _changed.Count + _filled.Count > 0 && !IsOfRuntime(memory, start, marks, count, before);
    }

    // Returns null if the runtime freed the heap.
    private static uint[]? ReadMarks(ProcessMemory memory, long marks, int count)
    {
        var held = new uint[Math.Max(1, (count + Covered - 1) / Covered)];

        return Fill(memory, MemoryMarshal.AsBytes(held.AsSpan()), marks) ? held : null;
    }

    private static bool Fill(ProcessMemory memory, Span<byte> bytes, long at)
    {
        try
        {
            return memory.Read(bytes, at) == bytes.Length;
        }
        catch (IOException)
        {
            return false;
        }
    }

    private void Compare(int[] block, int first, int length)
    {
        for (var at = 0; at < length; at++)
        {
            var held = MemoryMarshal.AsBytes(block.AsSpan(at, length - at));
            at += held.CommonPrefixLength(MemoryMarshal.AsBytes(_words.AsSpan(first + at, length - at))) / sizeof(int);
            if (at == length) return;

            (IsFilledIn(SeenAt(first + at), block[at] ^ _cover[at]) ? _filled : _changed).Add(first + at);
        }
    }

    private static bool IsFilledIn(int before, int now)
    {
        for (var differs = before ^ now; differs != 0; differs = (int)((uint)differs >> 8))
        {
            if ((byte)differs != 0 && (byte)before != 0) return false;

            before >>= 8;
        }

        return true;
    }

    // Stubs may change at any time. Zeros also become code when the runtime writes a new method and it marks that
    // method a moment later.
    private bool IsOfRuntime(ProcessMemory memory, long start, long marks, int count, uint[] before)
    {
        for (var wait = 0; wait < Waits; wait++)
        {
            if (wait > 0) Thread.Sleep(Pause);
            if (ReadMarks(memory, marks, count) is not { } now) return true;

            // Passing the current marks twice allows changed words only in stubs.
            if (!AreAllowed(memory, start, now, now, _changed)) return false;
            if (AreAllowed(memory, start, before, now, _filled)) return true;
        }

        return false;
    }

    // Determines whether every place belongs to stubs or to a newly marked method.
    private static bool AreAllowed(ProcessMemory memory, long start, uint[] before, uint[] now, List<int> places)
    {
        for (var at = 0; at < places.Count;)
        {
            var code = FindOwner(now, places[at]);
            if (code < 0) return false;

            var header = Read(memory, start + code - sizeof(long), 1)[0];
            if (header is <= 0 or >= Kinds
                && (FindStart(before, code) == code || !IsRecorded(memory, header, code)))
                return false;

            at = SkipCode(now, places, at, code);
        }

        return true;
    }

    // Requires the places in ascending order.
    private static int SkipCode(uint[] marks, List<int> places, int first, long code)
    {
        var last = places.Count;
        while (first + 1 < last)
        {
            var middle = (first + last) / 2;
            if (FindOwner(marks, places[middle]) == code) first = middle;
            else last = middle;
        }

        return last;
    }

    // The header in front of code belongs to it.
    private static long FindOwner(uint[] marks, int place)
    {
        return FindStart(marks, (long)place * sizeof(int) + sizeof(long));
    }

    private static bool IsRecorded(ProcessMemory memory, long record, long code)
    {
        foreach (var word in Read(memory, record, Recorded))
            if ((int)word > 0 && word >> 32 == code)
                return true;

        return false;
    }

    // Returns zeros where there is no memory.
    private static long[] Read(ProcessMemory memory, long at, int count)
    {
        var words = new long[count];

        return at > 0 && Fill(memory, MemoryMarshal.AsBytes(words.AsSpan()), at) ? words : new long[count];
    }

    // Returns the heap offset of the code at a position or a negative number. Marks are stored from the highest bits of
    // a word downwards. Newer runtime versions store the offset itself in a word covered by one method.
    private static long FindStart(uint[] marks, long at)
    {
        var own = at / Marked;
        var most = at % Marked / Step + 1;
        for (var word = Math.Min(own / Marks, marks.Length - 1); word >= 0; word--)
        {
            var read = marks[word];
            if ((read & Mark) > Marks) return (read & ~Mark) + ((read & Mark) - Marks - 1) * Step;

            for (var one = Math.Min(own, word * Marks + Marks - 1); one >= word * Marks; one--)
            {
                var mark = (read >> (Bits * (Marks - 1 - (int)(one % Marks)))) & Mark;
                if (mark != 0 && (one != own || mark <= most)) return one * Marked + (mark - 1) * Step;
            }
        }

        return -1;
    }

    private int SeenAt(int place)
    {
        return _words[place] ^ _cover[place % Block];
    }
}
