using CyutieVM.Core;
using CyutieVM.Core.Compile.Shaping.Blocks;
using Xunit;

namespace CyutieVM.Tests;

public sealed class ProgramCopierTests
{
    // A call picks its copy anew each time. Many calls therefore go through all of them.
    [Theory]
    [InlineData("0111111111111111")]
    [InlineData("0222222222222222")]
    [InlineData("0333333333333333")]
    [InlineData("0444444444444444")]
    public void EveryPathAnswersTheSame(string nonce)
    {
        using var sample = new SampleModule(typeof(LoopSamples));
        var keys = KeySchedule.Reproducible("tests"u8.ToArray(), Convert.FromHexString(nonce));

        var methods = sample.Methods.ToArray();

        var copies = ProgramCopier.Apply(
            keys, methods, methods.ToHashSet(), null, copiesLoops: true, new PathChooser(sample.Module, keys));

        Assert.True(copies is { Copied: > 0, Paths: > 0 }, copies.ToString());
        var changed = sample.Load(path => sample.Module.Write(path));
        foreach (var original in typeof(LoopSamples).GetMethods().Where(method => method.IsStatic))
            for (var given = 0; given < 25; given++)
            for (var again = 0; again < 8; again++)
                Assert.True(
                    Equals(original.Invoke(null, [given]), changed.GetMethod(original.Name)!.Invoke(null, [given])),
                    $"{original.Name}({given})");
    }
}
