using AsmResolver.DotNet;
using CyutieVM.CommandLine;
using CyutieVM.Core;
using CyutieVM.Core.Protection.Model;

namespace CyutieVM.Commands;

internal static class BuildOptions
{
    public static CompileOptions Create(ModuleDefinition module, BuildArguments build, BuildIdentity identity)
    {
        var protects = build.OutputPath is not null || build.ExplainRefusals;
        var options = build.Options with
        {
            EnableProtection = protects,
            Extraction = protects && build.Harden ? ExtractionPolicy.Hardening : ExtractionPolicy.Cost,
            SelectedMethods = MemberFinder.Select(module, build.Types, build.Methods),
            MethodDepths = MemberFinder.FindPlacements(module, build.Placements),
            Licence = identity.Licence,
            Keys = identity.Keys,
            Protections = CreatePlan(build)
        };

        return build.Config is { } config ? config.Apply(options) : options;
    }

    private static ProtectionPlan CreatePlan(BuildArguments build)
    {
        try
        {
            var plan = ProtectionPlan.Parse(build.Protections, build.Rounds, build.Without);

            // Throws for a plan with no valid order before time is spent compiling.
            ProtectionOrder.Of(ProtectionRegistry.Describe(), plan);

            return plan;
        }
        catch (ArgumentException refused)
        {
            throw CommandException.FromArgument(refused);
        }
    }
}
