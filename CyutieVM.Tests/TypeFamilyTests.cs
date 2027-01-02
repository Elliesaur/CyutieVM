using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Providers.Identity;
using Xunit;

namespace CyutieVM.Tests;

public sealed class TypeFamilyTests
{
    private const int Types = 40;

    [Theory]
    [InlineData(1, false)]
    [InlineData(2, false)]
    [InlineData(3, true)]
    [InlineData(4, true)]
    public void AQuestionPassesExactlyItsTypes(int seed, bool onAMap)
    {
        var random = new Random(seed);
        var families = new TypeFamilies(
            Enumerable.Range(0, 30).Select(_ => Enumerable.Range(0, Types).Where(_ => random.Next(6) == 0).ToList()));
        var tags = Tags(families, random, onAMap);

        var answered = 0;
        foreach (var members in families.Members)
        {
            if (tags.QuestionFor(members) is not { } question) continue;

            answered++;
            Assert.False(question.Passes(0));
            for (var type = 0; type < Types; type++)
                Assert.Equal(members.Contains(type), question.Passes(tags.TagFor(type, Types - 1 - type)));
        }

        Assert.NotEqual(0, answered);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AQuestionAboutOneTypePassesOnlyThatType(bool onAMap)
    {
        var tags = Tags(new TypeFamilies([Enumerable.Range(0, Types).ToList()]), new Random(5), onAMap);

        for (var asked = 0; asked < Types; asked++)
        {
            var question = tags.QuestionFor(asked);

            Assert.False(question.Passes(0));
            for (var type = 0; type < Types; type++)
                Assert.Equal(type == asked, question.Passes(tags.TagFor(type, type)));
        }
    }

    private static ITypeTags Tags(TypeFamilies families, Random random, bool onAMap)
    {
        var parameters = FormParameters.None
            .WithNumber(Identities.TypeCount, 64)
            .WithNumber(TypesAsPrimesProvider.PrimeSeed, random.NextInt64())
            .WithNumber(TypesOnAMapProvider.MapSeed, random.NextInt64())
            .WithNumber(TypesAsPrimesProvider.TagFactor, random.NextInt64() | 1);

        return onAMap ? new FamilyMap(families, parameters) : new FamilyPrimes(families, parameters);
    }
}
