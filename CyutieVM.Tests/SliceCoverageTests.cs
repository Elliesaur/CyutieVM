using CyutieVM.Core.Generate.Emit.Keys;
using Xunit;

namespace CyutieVM.Tests;

public sealed class SliceCoverageTests
{
    [Theory]
    [InlineData(206_000, 135)]
    [InlineData(8_000_005, 499)]
    [InlineData(3_001, 5)]
    public void SeveralSlicesReadEveryByte(int length, int sites)
    {
        var weights = new int[sites];
        var order = new int[sites];
        for (var at = 0; at < sites; at++)
        {
            weights[at] = 1 + at % 3;
            order[at] = sites - 1 - at;
        }

        var readers = new int[length];
        foreach (var (start, slice) in SliceCoverage.Lay(length, weights, order))
        {
            Assert.Equal(0, slice % sizeof(ulong));
            for (var at = start; at < start + slice; at++) readers[at]++;
        }

        Assert.True(readers.Min() >= 2, $"A byte has {readers.Min()} readers.");
    }
}
