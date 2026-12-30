using CyutieVM.Core.Compile.Options;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Providers.Program;
using CyutieVM.Core.Generate.Requirements;
using Xunit;

namespace CyutieVM.Tests;

public sealed class FormDescriptionTests
{
    [Fact]
    public void ASecondProgramFormSurvivesItsText()
    {
        var set = RequirementSet.Of([Requirement.Program], activationBound: 0, hostCallCount: 0);
        var described = FormDescription.Over(set)
            .With(new FormChoice(Requirement.Program, ProgramBodiesProvider.Name,
                FormParameters.None.WithNumber("blocks", 7)))
            .WithFastProgram(new FormChoice(Requirement.Program, FragmentedBlocksProvider.Name,
                FormParameters.None.WithChoice("order", "drawn")));

        var read = FormDescription.Deserialize(described.Serialize());

        Assert.Equal(ProgramBodiesProvider.Name, read.Of(Requirement.Program).Form);
        Assert.Equal(FragmentedBlocksProvider.Name, read.FastProgram?.Form);
        Assert.Equal("drawn", read.FastProgram?.Parameters.Choices["order"]);
        Assert.Equal(described.Serialize(), read.Serialize());
    }

    [Fact]
    public void OneProgramFormWritesNoSecond()
    {
        var set = RequirementSet.Of([Requirement.Program], activationBound: 0, hostCallCount: 0);
        var described = FormDescription.Over(set)
            .With(new FormChoice(Requirement.Program, ProgramBodiesProvider.Name, FormParameters.None));

        Assert.DoesNotContain("fast-program", described.Serialize());
        Assert.Null(FormDescription.Deserialize(described.Serialize()).FastProgram);
    }

    [Fact]
    public void MixingDrawsABlocksFormBesideFlattenedProgramsAndLeavesEveryOtherDrawAsItWas()
    {
        var set = RequirementSet.Of([.. FormDependencies.Order], activationBound: 4, hostCallCount: 1);
        var composer = new FormComposer(new FormCatalog(FormCatalog.Providers));
        var mixedAny = false;

        for (var seed = 1UL; seed <= 60; seed++)
        {
            var single = composer.Draw(set, seed);
            var mixed = composer.Draw(set, seed, new EngineEnvelope { MixesProgramForms = true });
            foreach (var (requirement, chosen) in single.Forms)
                Assert.Equal(chosen.Form, mixed.Of(requirement).Form);

            var primary = mixed.Of(Requirement.Program);
            if (primary.Form != ProgramBodiesProvider.Name)
            {
                Assert.Null(mixed.FastProgram);
                continue;
            }

            var fast = Assert.IsType<FormChoice>(mixed.FastProgram);
            Assert.True(PositionReader.Serves(fast.Form));
            Assert.NotEqual(primary.Form, fast.Form);
            Assert.Equal(PlacedBlocks.Ended(primary.Parameters), PlacedBlocks.Ended(fast.Parameters));
            composer.Check(mixed);
            mixedAny = true;
        }

        Assert.True(mixedAny);
    }

    [Fact]
    public void AvoidingFlatteningChangesOnlyTheDrawsThatFlatten()
    {
        var set = RequirementSet.Of([.. FormDependencies.Order], activationBound: 4, hostCallCount: 1);
        var composer = new FormComposer(new FormCatalog(FormCatalog.Providers));
        var replacedAny = false;

        for (var seed = 1UL; seed <= 60; seed++)
        {
            var drawn = composer.Draw(set, seed).Of(Requirement.Program).Form;
            var avoided = composer.Draw(set, seed, new EngineEnvelope { AvoidsFlattening = true })
                .Of(Requirement.Program).Form;

            if (drawn != ProgramBodiesProvider.Name)
            {
                Assert.Equal(drawn, avoided);
                continue;
            }

            Assert.True(PositionReader.Serves(avoided) && avoided != ProgramBodiesProvider.Name);
            replacedAny = true;
        }

        Assert.True(replacedAny);
    }
}
