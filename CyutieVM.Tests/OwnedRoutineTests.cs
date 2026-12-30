using CyutieVM.Core.Front.Collections;
using Xunit;

namespace CyutieVM.Tests;

public sealed class OwnedRoutineTests
{
    [Theory]
    [InlineData("present", true)]
    [InlineData("absent", false)]
    [InlineData("empty", true)]
    public void DictionaryTryGetValueAgreesWithDictionary(string key, bool found)
    {
        var dictionary = new Dictionary<string, string?> { ["present"] = "value", ["empty"] = null };

        var expected = dictionary.TryGetValue(key, out var expectedValue);
        var actual = OutRoutines.DictionaryTryGetValue(dictionary, key, out var actualValue);

        Assert.Equal(found, expected);
        Assert.Equal(expected, actual);
        Assert.Equal(expectedValue, actualValue);
    }

    [Fact]
    public void DictionaryTryGetValueLeavesTheDefaultOfAValueType()
    {
        var dictionary = new Dictionary<int, int> { [1] = 7 };

        Assert.False(OutRoutines.DictionaryTryGetValue(dictionary, 2, out var value));
        Assert.Equal(0, value);
    }

    [Fact]
    public void DictionaryTryGetValueRefusesANullKeyAsTheDictionaryDoes()
    {
        var dictionary = new Dictionary<string, int>();

        Assert.Throws<ArgumentNullException>(() => dictionary.TryGetValue(null!, out _));
        Assert.Throws<ArgumentNullException>(() => OutRoutines.DictionaryTryGetValue(dictionary, null!, out _));
    }

    [Fact]
    public void NullableSumsAgreeWithTheFrameworkAndOverflowAsItDoes()
    {
        int?[] values = [4, null, 9, null];
        double?[] fractions = [1.5, null, 2.25];

        Assert.Equal(values.Sum(), NullableRoutines.Sum(values));
        Assert.Equal(fractions.Sum(), NullableRoutines.Sum(fractions));
        Assert.Equal(0, NullableRoutines.Sum(new int?[] { null }));
        Assert.Throws<OverflowException>(() => NullableRoutines.Sum(new int?[] { int.MaxValue, 1 }));
    }

    [Theory]
    [InlineData(0, 2, 5)]
    [InlineData(3, 1, 5)]
    [InlineData(2, 2, 4)]
    [InlineData(0, 0, 0)]
    public void CopyWithinOneArrayAgreesWithTheFrameworkInEitherDirection(int from, int to, int length)
    {
        int[] expected = [1, 2, 3, 4, 5, 6, 7, 8];
        int[] actual = [.. expected];

        Array.Copy(expected, from, expected, to, length);
        ArrayRoutines.Copy(actual, from, actual, to, length);

        Assert.Equal(expected, actual);
    }

    [Fact]
    public void CopyRefusesWhatTheFrameworkRefusesUnderTheSameParameter()
    {
        var source = new byte[4];
        var destination = new byte[4];

        Assert.Equal(Refused(() => Array.Copy(source, 1, destination, 0, 4)),
            Refused(() => ArrayRoutines.Copy(source, 1, destination, 0, 4)));
        Assert.Equal(Refused(() => Array.Copy(source, 0, destination, 2, 3)),
            Refused(() => ArrayRoutines.Copy(source, 0, destination, 2, 3)));
        Assert.Equal(Refused(() => Array.Copy(source, -1, destination, 0, 1)),
            Refused(() => ArrayRoutines.Copy(source, -1, destination, 0, 1)));
        Assert.Equal(Refused(() => source.CopyTo(null!, 0)), Refused(() => ArrayRoutines.CopyTo(source, null!, 0)));
    }

    [Fact]
    public void CloneIsAShallowCopyOfItsOwn()
    {
        object[] held = [new object(), "text"];
        var copy = ArrayRoutines.Clone(held);

        Assert.NotSame(held, copy);
        Assert.Equal((object[])held.Clone(), copy);
        Assert.Same(held[0], copy[0]);
    }

    [Theory]
    [InlineData(3)]
    [InlineData(5)]
    [InlineData(0)]
    public void ResizeAgreesWithTheFramework(int size)
    {
        int[]? expected = [1, 2, 3, 4];
        int[]? actual = [1, 2, 3, 4];
        int[]? none = null;

        Array.Resize(ref expected, size);
        ArrayRoutines.Resize(ref actual, size);
        ArrayRoutines.Resize(ref none, size);

        Assert.Equal(expected, actual);
        Assert.Equal(new int[size], none);
    }

    public static TheoryData<double?[]> NullableRuns => new()
    {
        new double?[] { null, 5, null, -3 },
        new double?[] { double.NaN, 2, null, 7 },
        new double?[] { 4, double.NaN, -1 },
        new double?[] { double.NaN },
        new double?[] { null },
        new double?[] { },
        new double?[] { 1e30, 3.25, 1e30 }
    };

    [Theory]
    [MemberData(nameof(NullableRuns))]
    public void NullableAggregatesAgreeWithTheFramework(double?[] run)
    {
        float?[] singles = [.. run.Select(value => (float?)value)];
        decimal?[] decimals = [.. run.Where(value => value is null || double.IsFinite(value.Value) && value < 1e20)
            .Select(value => (decimal?)value)];
        int?[] whole = [.. decimals.Select(value => (int?)value)];

        Assert.Equal(run.Max(), NullableRoutines.Max(run));
        Assert.Equal(run.Min(), NullableRoutines.Min(run));
        Assert.Equal(run.Sum(), NullableRoutines.Sum(run));
        Assert.Equal(run.Average(), NullableRoutines.Average(run));
        Assert.Equal(singles.Max(), NullableRoutines.Max(singles));
        Assert.Equal(singles.Min(), NullableRoutines.Min(singles));
        Assert.Equal(singles.Sum(), NullableRoutines.Sum(singles));
        Assert.Equal(singles.Average(), NullableRoutines.Average(singles));
        Assert.Equal(decimals.Max(), NullableRoutines.Max(decimals));
        Assert.Equal(decimals.Average(), NullableRoutines.Average(decimals));
        Assert.Equal(whole.Min(), NullableRoutines.Min(whole));
        Assert.Equal(whole.Average(), NullableRoutines.Average(whole));
        Assert.Equal(run.Max(value => (long?)value), NullableRoutines.Max(run, value => (long?)value));
    }

    [Fact]
    public void NullableSelectorsAreCheckedBeforeAnyElementIsSelected()
    {
        Assert.Throws<ArgumentNullException>("selector",
            () => NullableRoutines.Max(Array.Empty<int>(), (Func<int, int?>)null!));
        Assert.Throws<OverflowException>(() => NullableRoutines.Average(new long?[] { long.MaxValue, 1 }));
    }

    [Fact]
    public void SelectManyPairsInTheFrameworksOrderAndWalksOnlyWhenWalked()
    {
        int[] outer = [1, 2, 3];
        var walked = 0;
        IEnumerable<int> Inner(int count)
        {
            walked++;
            return Enumerable.Range(0, count);
        }

        var pairs = QueryRoutines.SelectMany(outer, Inner, (item, inner) => item * 10 + inner);

        Assert.Equal(0, walked);
        Assert.Equal(outer.SelectMany(Inner, (item, inner) => item * 10 + inner), pairs);
        Assert.Throws<ArgumentNullException>("collectionSelector",
            () => QueryRoutines.SelectMany(outer, (Func<int, IEnumerable<int>>)null!, (item, inner) => item));
        Func<int, int, IEnumerable<int>> indexed = (item, index) => Enumerable.Repeat(index, item);
        Assert.Equal(outer.SelectMany(indexed, (item, inner) => item * 10 + inner),
            QueryRoutines.SelectMany(outer, indexed, (item, inner) => item * 10 + inner));
    }

    private static (Type, string?) Refused(Action action)
    {
        var refused = Assert.ThrowsAny<ArgumentException>(action);

        return (refused.GetType(), refused.ParamName);
    }
}
