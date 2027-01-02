using CyutieVM.Core.Generate;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Providers.Masking;
using CyutieVM.Core.Generate.Requirements;
using Xunit;

namespace CyutieVM.Tests;

public sealed class MaskingFormTests
{
    private const ulong Seeds = 1500;

    private static readonly ulong[] Values = [0, 1, 2, 60, ulong.MaxValue, 1UL << 63, 0x0123456789ABCDEF];

    private static readonly RequirementSet Needed =
        RequirementSet.Of([Requirement.Seed, Requirement.Masking], activationBound: 0, hostCallCount: 0);

    public static TheoryData<string> Forms { get; } =
        [.. FormCatalog.Providers.OfType<IMaskingForm>().Select(form => form.Form)];

    [Theory]
    [MemberData(nameof(Forms))]
    public void AFormTakesBackWhatItStores(string name)
    {
        var form = FormCatalog.Providers.OfType<IMaskingForm>().Single(one => one.Form == name);
        var seed = FormCatalog.Providers.OfType<ISeedForm>().First();
        for (var at = 1UL; at <= Seeds; at++)
        {
            var described = FormDescription.Over(Needed);
            var words = new SeedWords(seed, at, seed.Choose(at, described).Parameters);
            var parameters = form.Choose(at, described).Parameters;
            foreach (var lifetime in MaskingSites.Covered)
            foreach (var position in MaskingSites.Positions)
            {
                var place = MaskingSites.PlacementAt(lifetime, position);
                foreach (var value in Values)
                {
                    var word = form.Mask(unchecked((long)value), place, words, parameters);

                    Assert.Equal(value, unchecked((ulong)form.Unmask(word, place, words, parameters)));
                }
            }
        }
    }

    // The first choice for 11164 stores evenly spaced words and the one for 121987 stores a value alike twice.
    [Theory]
    [InlineData(1, 6000)]
    [InlineData(11164, 1)]
    [InlineData(121987, 1)]
    public void NoDrawRevealsWhichLocationsAgree(ulong first, int count)
    {
        var composer = new FormComposer(new FormCatalog(FormCatalog.Providers));
        for (var at = 0; at < count; at++) composer.Check(composer.Draw(Needed, first + (ulong)at));
    }

    [Fact]
    public void HalvesHideHowTwoValuesDiffer()
    {
        ulong[] keys = [0x9E3779B97F4A7C15, 0xD6E8FEB86659FD93];
        for (var at = 0UL; at < Seeds; at++)
        {
            var chain = MaskChain.ChooseMixes(new WordStream(at, 1));
            HashSet<ulong> flipped = [];
            HashSet<ulong> apart = [];
            for (var value = 0UL; value < 64; value += 2)
            {
                var first = chain.Apply(value, keys);
                var second = chain.Apply(value + 1, keys);
                flipped.Add(first ^ second);
                apart.Add(unchecked(second - first));
            }

            Assert.Equal(32, flipped.Count);
            Assert.Equal(32, apart.Count);
        }
    }

    [Fact]
    public void EveryChainTakesAKeyAndMovesBitsAndComputes()
    {
        HashSet<string> shapes = [];
        for (var at = 0UL; at < Seeds; at++)
        {
            var steps = MaskChain.Choose(new WordStream(at, 1)).Steps;
            shapes.Add(string.Join(" ", steps.Select(step => step.Operation)));

            Assert.InRange(steps.Count, 3, 5);
            Assert.True(Has(MaskOperation.Add, MaskOperation.Subtract, MaskOperation.Xor));
            Assert.True(Has(MaskOperation.Rotate, MaskOperation.Fold, MaskOperation.Xor));
            Assert.True(Has(MaskOperation.Add, MaskOperation.Subtract, MaskOperation.Multiply));
            Assert.NotEqual(MaskOperation.Xor, steps[0].Operation);

            bool Has(params MaskOperation[] any)
            {
                return steps.Any(step => any.Contains(step.Operation));
            }
        }

        Assert.True(shapes.Count > 200, $"Only {shapes.Count} different chains.");
    }
}
