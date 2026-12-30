using CyutieVM.Core.Protection.Model;

namespace CyutieVM.Commands;

internal static class ListProtectionsCommand
{
    private const string Introduction =
        """
        Protections in the order a build runs them. A 'program' protection rewrites
        the input assembly and a 'runtime' one the interpreter injected into it.

        """;

    private const string Syntax =
        """

        Each one runs once by default.
          name:times        run one protection that many times
          name/stage:times  run one stage of a repeatable protection that many times
          --rounds N        run the repeatable protections N times. The rest run once
        """;

    public static int Run()
    {
        var protections = ProtectionRegistry.Describe();
        var plan = new ProtectionPlan
        {
            Protections = [.. protections.Select(protection => new ProtectionSelection(protection.Name))], Rounds = 1
        };

        Console.WriteLine(Introduction);
        foreach (var (protection, _) in ProtectionOrder.Of(protections, plan))
        {
            var repeats = protection.Repeatable ? "repeatable" : "once only";
            var follows = protection.After.Count == 0
                ? "runs first"
                : $"follows {string.Join(", ", protection.After)}";
            Console.WriteLine(
                $"  {protection.Name,-16} {protection.Phase,-8} {protection.Rank,-14} {repeats,-11} {follows}");

            if (protection.Stages.Count > 0)
                Console.WriteLine(
                    $"  {string.Empty,-16} stages: {string.Join(", ", protection.Stages.Select(stage => stage.Name))}");
        }

        Console.WriteLine(Syntax);

        return 0;
    }
}
