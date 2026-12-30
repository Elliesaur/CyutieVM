using System.Runtime.InteropServices;
using CyutieVM.Core.Front.AntiDebug;
using Xunit;

namespace CyutieVM.Tests;

public sealed class AntiDebugReaderTests
{
    [Fact]
    public void ProcessorChecksAgreeWithSoftwareReferences()
    {
        var reported = AntiDebugServices.Parts.Available();
        var random = new Random(1);

        for (var i = 0; i < 50_000; i++)
        {
            var seed = (long)(((ulong)(uint)random.Next() << 32) | (uint)random.Next());

            Assert.Equal(reported, AntiDebugServices.Parts.Correct(seed));
        }
    }

    [Theory]
    [InlineData(0L)]
    [InlineData(-1L)]
    [InlineData(1L)]
    [InlineData(long.MinValue)]
    [InlineData(long.MaxValue)]
    [InlineData(0xFFFFFFFFL)]
    public void ProcessorChecksAgreeAtEdgeValues(long seed)
    {
        Assert.Equal(AntiDebugServices.Parts.Available(), AntiDebugServices.Parts.Correct(seed));
    }

    [Fact]
    public void EnvironmentReaderSeesStartVariable()
    {
        if (!OperatingSystem.IsLinux() || Environment.GetEnvironmentVariable("PATH") is not { Length: > 0 } path)
            return;

        const long key = 0x5DEECE66DL;
        var digest = AntiDebugServices.HashName("PATH".ToCharArray(), key);

        Assert.Equal(path[0], AntiDebugServices.ReadEnvironment(key, digest, 0, 0, 0, 0, 0) & 255);
    }

    [Fact]
    public void TracerReaderFindsEventSource()
    {
        AntiDebugServices.CheckTracing();

        Assert.NotNull(AntiDebugServices.Source);
    }

    [Fact]
    public void AddressLayoutReadsCleanInAnOrdinaryProcess()
    {
        if (RuntimeInformation.ProcessArchitecture != Architecture.X64 || !OperatingSystem.IsLinux())
            return;

        for (var i = 0; i < 10_000; i++)
            Assert.Equal(0L, AntiDebugServices.CheckAddressBand());
    }
}
