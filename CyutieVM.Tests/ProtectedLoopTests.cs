using AsmResolver.DotNet;
using CyutieVM.Core;
using Xunit;

namespace CyutieVM.Tests;

public sealed class ProtectedLoopTests
{
    private static readonly string[] Names = [nameof(LoopSamples.Swaps), nameof(LoopSamples.Strides)];

    // A swap needs a value of the turn before it. Strides have merges that go away once the outer loop is written out.
    [Theory]
    [InlineData("0333333333333333")]
    [InlineData("0777777777777777")]
    public void ProtectedLoopsAnswerTheSame(string nonce)
    {
        using var sample = new SampleModule(typeof(LoopSamples), Names);
        var result = new WholeProgramCompiler(new CompileOptions
        {
            Keys = KeySchedule.Reproducible("tests"u8.ToArray(), Convert.FromHexString(nonce)),
            EnableProtection = true,
            SelectedMethods = new HashSet<MethodDefinition>(sample.Methods)
        }).Protect(sample.Module);
        Assert.Equal(0, result.Report.MethodsRefused);

        var changed = sample.Load(result.Write);
        foreach (var name in Names)
            for (var given = 0; given < 12; given++)
                Assert.True(
                    Equals(
                        typeof(LoopSamples).GetMethod(name)!.Invoke(null, [given]),
                        changed.GetMethod(name)!.Invoke(null, [given])),
                    $"{name}({given})");
    }
}
