using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using CyutieVM.Core.Front.Metadata;
using Xunit;

namespace CyutieVM.Tests;

public sealed class VarianceTests
{
    private static readonly ModuleDefinition Module =
        ModuleDefinition.FromFile(typeof(VarianceTests).Assembly.Location);

    [Theory]
    [InlineData(typeof(IEnumerable<string[]>), typeof(IEnumerable<string>), false)]
    [InlineData(typeof(IEnumerable<string>), typeof(IEnumerable<string>), true)]
    [InlineData(typeof(IEnumerable<ArgumentException>), typeof(IEnumerable<Exception>), true)]
    [InlineData(typeof(IEnumerable<string[]>), typeof(IEnumerable<object[]>), true)]
    [InlineData(typeof(IEnumerable<string>), typeof(IEnumerable<string[]>), false)]
    [InlineData(typeof(IEnumerable<object[]>), typeof(IEnumerable<int[]>), false)]
    [InlineData(typeof(IEnumerable<ArgumentException[]>), typeof(IEnumerable<Exception[]>), true)]
    [InlineData(typeof(IEnumerable<int>), typeof(IEnumerable<object>), false)]
    [InlineData(typeof(IList<ArgumentException>), typeof(IList<Exception>), false)]
    [InlineData(typeof(IComparer<Exception>), typeof(IComparer<ArgumentException>), true)]
    public void ImplementedInstantiationStandsOnlyWhereItConverts(Type implemented, Type wanted, bool expected)
    {
        var have = (GenericInstanceTypeSignature)Module.DefaultImporter.ImportTypeSignature(implemented);
        var want = (GenericInstanceTypeSignature)Module.DefaultImporter.ImportTypeSignature(wanted);

        Assert.Equal(expected, Variance.MayStandFor(have, want));
    }

    [Theory]
    [InlineData(typeof(string), typeof(IEnumerable<char>), true)]
    [InlineData(typeof(string), typeof(IEnumerable<int>), false)]
    [InlineData(typeof(string), typeof(IEnumerable<object>), false)]
    [InlineData(typeof(List<string>), typeof(IEnumerable<object>), true)]
    [InlineData(typeof(List<int>), typeof(IReadOnlyList<int>), true)]
    [InlineData(typeof(List<int>), typeof(IEnumerable<long>), false)]
    [InlineData(typeof(Dictionary<string, int>), typeof(IEnumerable<KeyValuePair<string, int>>), true)]
    [InlineData(typeof(ArgumentNullException), typeof(Exception), true)]
    [InlineData(typeof(Exception), typeof(ArgumentException), false)]
    public void TypeConvertsOnlyThroughWhatItImplementsWithItsOwnArguments(Type from, Type to, bool expected)
    {
        var source = Module.DefaultImporter.ImportTypeSignature(from);
        var target = Module.DefaultImporter.ImportTypeSignature(to);

        Assert.Equal(expected, Variance.MayConvert(source, target));
    }
}
