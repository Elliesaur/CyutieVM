using System.Numerics;
using CyutieVM.Core.Generate.Emit.Faces;
using Xunit;

namespace CyutieVM.Tests;

public sealed class TwoFacedBodyTests
{
    private const long FirstNumber = 0x24037A27;
    private const long SecondNumber = 0x04C3A8B7;

    private static readonly string[] Names =
    [
        nameof(FacedSamples.Mixes), nameof(FacedSamples.MixesOtherwise), nameof(FacedSamples.Loops),
        nameof(FacedSamples.ReadsAnArray), nameof(FacedSamples.Catches)
    ];

    public static TheoryData<string, string> Pairs { get; } = AllPairs();

    [Theory]
    [MemberData(nameof(Pairs))]
    public void ASharedBodyAnswersAsEachOfTheTwo(string first, string second)
    {
        using var sample = new SampleModule(typeof(FacedSamples));
        var front = FacedBody.Read(sample.Methods.Single(method => method.Name == first), FirstNumber)!;
        var back = FacedBody.Read(sample.Methods.Single(method => method.Name == second), SecondNumber)!;

        TwoFacedBody.Write(front, back, BitOperations.TrailingZeroCount(FirstNumber ^ SecondNumber));
        back.Method.DeclaringType!.Methods.Remove(back.Method);

        var changed = sample.Load(path => sample.Module.Write(path));
        for (var input = 0UL; input < 30; input++)
        {
            Assert.Equal(Run(typeof(FacedSamples), first, 0, input), Run(changed, first, FirstNumber, input));
            Assert.Equal(Run(typeof(FacedSamples), second, 0, input), Run(changed, first, SecondNumber, input));
        }
    }

    private static (object? Result, object? Trace) Run(Type type, string name, long number, ulong input)
    {
        type.GetField(nameof(FacedSamples.Input))!.SetValue(null, input);
        type.GetField(nameof(FacedSamples.Trace))!.SetValue(null, 1UL);

        return (type.GetMethod(name)!.Invoke(null, [(ulong)number]),
            type.GetField(nameof(FacedSamples.Trace))!.GetValue(null));
    }

    private static TheoryData<string, string> AllPairs()
    {
        TheoryData<string, string> pairs = [];
        foreach (var first in Names)
        foreach (var second in Names.Where(name => name != first))
            pairs.Add(first, second);

        return pairs;
    }
}
