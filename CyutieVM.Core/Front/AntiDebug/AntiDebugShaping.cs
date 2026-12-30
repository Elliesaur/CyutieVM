using AsmResolver.DotNet;
using CyutieVM.Core.Compile.Injection.Extensions;
using CyutieVM.Core.Compile.Shaping.Engine;
using CyutieVM.Core.Generate.Forms;

namespace CyutieVM.Core.Front.AntiDebug;

internal static class AntiDebugShaping
{
    private static readonly string[] UnshapedMethods = [nameof(AntiDebugServices.MeasureScan), "Returning"];

    public static void Shape(TypeDefinition services, CompileOptions options)
    {
        List<TypeDefinition> types = [.. new[] { services }.SelfAndNested()];
        List<(TypeDefinition From, MethodDefinition Method)> parked =
        [
            .. types.SelectMany(type => type.Methods.Select(method => (From: type, Method: method)))
                .Where(pair => UnshapedMethods.Contains(pair.Method.Name?.Value))
        ];

        foreach (var (from, method) in parked) from.Methods.Remove(method);

        try
        {
            // Every service is a root. Readers for other platforms ship although no call reaches them.
            var shaping = new RuntimeShaping(
                options.Keys,
                [.. types.SelectMany(type => type.Methods)],
                types,
                options.NameStyle);

            foreach (var stage in Stages(options)) stage.Run(types, shaping);

            // Each hardening call numbers sites from zero under its own set name. A service numbered with the injected
            // copy would get identities from the key of another site.
            RuntimeBranchHardener.HardenMethods(
                [.. types.SelectMany(type => type.Methods)],
                options.Keys,
                RuntimeBranchHardener.Services,
                TargetEngine.DrawsIdentities(options),
                options.IdentityPredicates);
        }
        finally
        {
            foreach (var (from, method) in parked) from.Methods.Add(method);
        }
    }

    private static IReadOnlyList<IProtectionStage> Stages(CompileOptions options)
    {
        return
        [
            new RuntimeOpeningShuffler(),
            .. options.ZeroTerms ? (IProtectionStage[]) [new RuntimeMbaDiversifier()] : [],
            .. options.BodySplits ? (IProtectionStage[]) [new RuntimeBodyDiversifier()] : [],
            new RuntimeMemberShuffler(),
            new RuntimeHandlerLayout()
        ];
    }
}
