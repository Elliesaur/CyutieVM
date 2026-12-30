using CyutieVM.Core.Front.Collections;
using Xunit;

namespace CyutieVM.Tests;

public sealed class OwnedSpanTests
{
    [Fact]
    public void ASliceReadsOnlyItsOwnElements()
    {
        int[] values = [1, 2, 3, 4];
        var slice = new CustomSpan<int>(values).Slice(1, 2);

        Assert.Equal([2, 3], slice.ToArray());
        Assert.Throws<IndexOutOfRangeException>(() => new Span<int>(values).Slice(1, 2)[2]);
        Assert.Throws<IndexOutOfRangeException>(() => slice[2]);
    }

    [Fact]
    public void AWriteThroughASliceReachesTheArray()
    {
        int[] values = [1, 2, 3, 4];
        var slice = new CustomSpan<int>(values).Slice(2);

        slice[0] = 9;
        slice.Slice(1).Fill(7);

        Assert.Equal([1, 2, 9, 7], values);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 0)]
    public void ACopyBetweenOverlappingPartsOfOneArrayAgreesWithSpan(int from, int to)
    {
        int[] expected = [1, 2, 3, 4, 5];
        int[] actual = [1, 2, 3, 4, 5];

        new Span<int>(expected, from, 4).CopyTo(new Span<int>(expected, to, 4));
        new CustomSpan<int>(actual, from, 4).CopyTo(new CustomSpan<int>(actual, to, 4));

        Assert.Equal(expected, actual);
    }

    [Theory]
    [InlineData(-1234, 8, "")]
    [InlineData(-1234, 3, "")]
    [InlineData(255, 8, "X4")]
    public void TryFormatAgreesWithTheFrameworkAndWritesNothingWhereItDoesNotFit(int value, int room, string format)
    {
        var expected = new char[room];
        var actual = new char[room];

        var expectedFits = value.TryFormat(expected, out var expectedWritten, format, null);
        var actualFits = SpanRoutines.TryFormat(value, actual, out var actualWritten, format, null);

        Assert.Equal(expectedFits, actualFits);
        Assert.Equal(expectedWritten, actualWritten);
        Assert.Equal(new string(expected, 0, expectedWritten), new string(actual, 0, actualWritten));
        if (!actualFits) Assert.All(actual, character => Assert.Equal('\0', character));
    }
}
