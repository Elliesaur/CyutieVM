using System.Runtime.InteropServices;
using CyutieVM.Core.Vm;
using Xunit;

namespace CyutieVM.Tests;

// The heap has a method, a block of stubs, a long method and free memory. Its marks lie behind it and then the record
// of a method that is written later.
public sealed class SeenHeapTests : IDisposable
{
    private const int Words = 20000;
    private const int Stubs = 1000;
    private const int Long = 1200;
    private const int Zero = Long + 5;
    private const int Free = 15000;
    private const int Late = Free + 3;

    private readonly ProcessMemory _memory = new();
    private readonly nint _place = Marshal.AllocHGlobal((Words + Words / 64 + 1 + 6) * sizeof(long));
    private readonly long[] _held = [.. Enumerable.Range(1, Words).Select(at => at * 0x0101010101010101L)];
    private readonly uint[] _marks = new uint[Words / 32 + 1];
    private readonly SeenHeap _heap = new();

    public SeenHeapTests()
    {
        Array.Clear(_held, Free, Words - Free);
        _held[Stubs - 1] = 4;
        _held[Zero] = 0;
        foreach (var start in new[] { 8, Stubs, Long }) Mark(start);

        Assert.False(IsWrittenOver(Words));
    }

    [Fact]
    public void UntouchedCodeIsNotFound()
    {
        Assert.False(IsWrittenOver(Words));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(8)]
    [InlineData(Stubs - 2)]
    [InlineData(Long - 1)]
    [InlineData(Long)]
    [InlineData(Free - 1)]
    public void OneChangedByteOfAMethodIsFound(int place)
    {
        _held[place] ^= 0x80;

        Assert.True(IsWrittenOver(Words));
    }

    [Theory]
    [InlineData(Stubs)]
    [InlineData(Long - 2)]
    public void StubsMayChange(int place)
    {
        _held[place] ^= 0x80;

        Assert.False(IsWrittenOver(Words));
    }

    [Fact]
    public void WordsThatOneMethodCoversMayNameIt()
    {
        for (var word = Long / 32 + 1; word < _marks.Length; word++) _marks[word] = Long * 8 + 9;
        _held[Stubs] ^= 0x80;

        Assert.False(IsWrittenOver(Words));

        _held[Free - 1] ^= 0x80;

        Assert.True(IsWrittenOver(Words));
    }

    [Fact]
    public void AMethodWrittenSinceIsNotFound()
    {
        WriteLate();
        Mark(Late);

        Assert.False(IsWrittenOver(Words));
    }

    [Fact]
    public async Task AMethodThatIsMarkedAMomentLaterIsNotFound()
    {
        WriteLate();
        var marks = Task.Run(() =>
        {
            Thread.Sleep(50);
            Mark(Late);
            Marshal.Copy((int[])(object)_marks, 0, _place + Words * sizeof(long), _marks.Length);
        });

        Assert.False(IsWrittenOver(Words));

        await marks;
    }

    // Two threads may look at once and the one that listed the heap first may come last.
    [Fact]
    public void AnOlderListOfTheHeapDoesNotSpeakForWhatIsBehindItsEnd()
    {
        WriteLate();
        Mark(Late);

        Assert.False(IsWrittenOver(Late - 8));
        Assert.False(IsWrittenOver(Words));

        _held[Late + 100] = 0x90;

        Assert.True(IsWrittenOver(Words));
    }

    [Theory]
    [InlineData(Free)]
    [InlineData(Late - 2)]
    [InlineData(Late + 100)]
    public void AFilledGapIsFound(int place)
    {
        Mark(Late);
        WriteLate();

        Assert.False(IsWrittenOver(Words));

        _held[place] = 0x90;

        Assert.True(IsWrittenOver(Words));
    }

    [Fact]
    public void AFilledGapThatOnlyAMarkClaimsIsFound()
    {
        Mark(Late);
        _held[Late] = 0x90;

        Assert.True(IsWrittenOver(Words));
    }

    [Fact]
    public void AFilledZeroOfAMethodIsFound()
    {
        _held[Zero] = 0x11223344;

        Assert.True(IsWrittenOver(Words));
    }

    [Fact]
    public void AnotherHeapInTheSamePlaceIsRememberedAnew()
    {
        for (var at = 0; at < Words; at++) _held[at] = ~_held[at];

        Assert.False(IsWrittenOver(Words / 4));
        Assert.False(IsWrittenOver(Words / 3));

        _held[8] ^= 1;

        Assert.True(IsWrittenOver(Words / 3));
    }

    public void Dispose()
    {
        ((IDisposable)_memory).Dispose();
        Marshal.FreeHGlobal(_place);
    }

    private void Mark(int start)
    {
        _marks[start / 32] |= (uint)(start % 4 * 2 + 1) << (28 - start / 4 % 8 * 4);
    }

    // The word in front of a method points to its record with the part count and the position of the first part.
    private void WriteLate()
    {
        var record = _place + (Words + Words / 64 + 1) * sizeof(long);
        for (var at = 0; at < 6; at++)
            Marshal.WriteInt64(record, at * sizeof(long), at == 4 ? Late * 8L << 32 | 1 : at);

        _held[Late - 1] = record;
        for (var at = Late; at < Late + 100; at++) _held[at] = 0x4890909090909090;
    }

    private bool IsWrittenOver(int count)
    {
        var marks = _place + Words * sizeof(long);
        Marshal.Copy(_held, 0, _place, Words);
        Marshal.Copy((int[])(object)_marks, 0, marks, _marks.Length);

        return _heap.IsWrittenOver(_memory, _place, _place + count * sizeof(long), marks);
    }
}
