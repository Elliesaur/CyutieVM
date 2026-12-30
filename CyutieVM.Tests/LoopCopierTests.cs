using AsmResolver.DotNet;
using CyutieVM.Core.Compile;
using CyutieVM.Core.Compile.Shaping.Blocks;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Front.Ssa;
using CyutieVM.Core.Passes;
using Xunit;

namespace CyutieVM.Tests;

public sealed class LoopCopierTests
{
    private const int Room = 1000;

    [Fact]
    public void CopiedLoopsAnswerTheSame()
    {
        using var sample = new SampleModule(typeof(LoopSamples));
        foreach (var method in sample.Methods)
        {
            var copier = new LoopCopier(method);
            copier.Unroll(Room);
            copier.Copy(Room, new Random(method.Name!.Length));

            Assert.True(copier.Unrolled + copier.Copied > 0, $"{method.Name} kept its loops.");
        }

        var changed = sample.Load(path => sample.Module.Write(path));
        foreach (var original in typeof(LoopSamples).GetMethods().Where(method => method.IsStatic))
            for (var given = 0; given < 25; given++)
                Assert.True(
                    Equals(original.Invoke(null, [given]), changed.GetMethod(original.Name)!.Invoke(null, [given])),
                    $"{original.Name}({given})");
    }

    [Theory]
    [InlineData(nameof(LoopSamples.CountsUp))]
    [InlineData(nameof(LoopSamples.CountsDown))]
    public void ALoopWithAFixedCountIsGone(string name)
    {
        using var sample = new SampleModule(typeof(LoopSamples));
        var method = sample.Methods.Single(one => one.Name == name);
        var copier = new LoopCopier(method);

        copier.Unroll(Room);

        Assert.Equal((1, 0), (copier.Unrolled, copier.Copied));
        Assert.False(HasLoop(method));
    }

    [Theory]
    [InlineData(nameof(LoopSamples.ReadsBackwards))]
    [InlineData(nameof(LoopSamples.ReadsBackwardsWithoutSign))]
    public void ALoopWithAnUnknownCountStaysALoop(string name)
    {
        using var sample = new SampleModule(typeof(LoopSamples));
        var method = sample.Methods.Single(one => one.Name == name);
        var copier = new LoopCopier(method);

        copier.Unroll(Room);
        copier.Copy(Room, new Random(1));

        Assert.Equal((0, 2), (copier.Unrolled, copier.Copied));
        Assert.True(HasLoop(method));
    }

    // The last copy of a loop with a fixed count keeps a branch back that the optimizer finds unreachable.
    private static bool HasLoop(MethodDefinition method)
    {
        var cfg = EchoCfg.Build(method);
        new PassManager(Compiler.OptimizationPipeline).Run(cfg, SsaBuilder.Build(cfg));

        return cfg.Blocks.Any(block => block.Successors.Any(next => next.Offset <= block.Offset));
    }
}
