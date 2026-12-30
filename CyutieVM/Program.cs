using CyutieVM.CommandLine;
using CyutieVM.Commands;
using CyutieVM.Core.Compile.Config;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Select;

namespace CyutieVM;

/// <summary>Runs the command that the first argument names. An assembly starts a build.</summary>
internal static class Program
{
    private static int Main(string[] args)
    {
        try
        {
            return Run(args);
        }
        catch (CommandException refused)
        {
            refused.Write(Console.Error);

            return 1;
        }
    }

    private static int Run(string[] args)
    {
        if (args.Length == 0)
        {
            Usage.Write(Console.Error);

            return 1;
        }

        var rest = new ArgumentReader(args.Skip(1));

        return args[0] switch
        {
            "--help" or "-h" => ShowHelp(),
            "--version" => ShowVersion(),
            "--list-protections" => ListProtectionsCommand.Run(),
            "--verify-artifact" => VerifyArtifactCommand.Run(rest),
            "--fingerprint" => FingerprintCommand.Run(rest),
            "--drive-engine" => DriveEngineCommand.Run(rest),
            _ => Build(args[0], rest)
        };
    }

    private static int Build(string input, ArgumentReader rest)
    {
        if (!File.Exists(input))
            throw input.StartsWith('-')
                ? ArgumentReader.Unrecognized(input)
                : new CommandException($"There is no file at '{input}'.");

        var build = BuildArgumentParser.Parse(input, rest);
        try
        {
            var identity = BuildIdentity.Create(build);
            if (build.RecipePath is { } recipe)
                File.WriteAllText(recipe, BuildRecipe.Of(identity.Mark, build.Nonce, input, build.Config?.Path).Toml);

            if (build.OutputPath is { } output) ProtectCommand.Run(build, identity, output);
            else MeasureCommand.Run(build, identity);

            return 0;
        }
        catch (NotSupportedException refused)
        {
            throw new CommandException(refused.Message, build.ExplainRefusals ? refused.InnerException : null);
        }
        catch (Exception refused) when (refused is FormCompositionException or CollapsedComparisonException)
        {
            throw new CommandException(refused.Message);
        }
    }

    private static int ShowHelp()
    {
        Usage.Write(Console.Out);

        return 0;
    }

    private static int ShowVersion()
    {
        Console.WriteLine(Usage.Version);

        return 0;
    }
}
