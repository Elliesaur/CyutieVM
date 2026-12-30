using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Front.AntiDebug;
using Xunit;

namespace CyutieVM.Tests;

public sealed class AntiDebugTrapTests
{
    private const int Inputs = 4000;

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void ATrapGivesAFewWrongNumbersOnlyWhileWatched(int seed)
    {
        using var sample = new SampleModule(typeof(NumberSamples));
        var type = sample.Methods.First().DeclaringType!;
        var word = new FieldDefinition(
            "Found", FieldAttributes.Public | FieldAttributes.Static,
            new FieldSignature(sample.Module.CorLibTypeFactory.Int64));
        type.Fields.Add(word);
        var literals = DataOnlyLiterals.Of(sample.Module, new HashSet<MethodDefinition>(), null, false).Eligible;

        var set = AntiDebugTraps.Set(
            sample.Module, literals, new HashSet<MethodDefinition>(), [word], literals.Count, new Random(seed));

        Assert.Equal(3, set);
        var changed = sample.Load(path => sample.Module.Write(path));
        Assert.Equal(0, CountWrong(changed));

        changed.GetField("Found")!.SetValue(null, 0x4000000000000000L);

        // Each of the three traps takes one input in eight.
        Assert.InRange(CountWrong(changed), Inputs / 5, Inputs / 2);
    }

    private static int CountWrong(Type changed)
    {
        var original = typeof(NumberSamples).GetMethod(nameof(NumberSamples.Mix))!.CreateDelegate<Func<long, long>>();
        var compiled = changed.GetMethod(nameof(NumberSamples.Mix))!.CreateDelegate<Func<long, long>>();

        return Enumerable.Range(0, Inputs).Count(input => original(input) != compiled(input));
    }
}
