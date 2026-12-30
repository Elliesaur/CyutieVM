using CyutieVM.CommandLine;
using CyutieVM.Core;
using CyutieVM.Reports;

namespace CyutieVM.Commands;

internal static class ProtectCommand
{
    public static void Run(BuildArguments build, BuildIdentity identity, string outputPath)
    {
        var module = InputModule.Read(build.InputPath);
        var options = BuildOptions.Create(module, build, identity);

        // The methods are counted first because the compiler changes the module.
        var methodsWithBody = options.SelectedMethods?.Count(method => method.CilMethodBody is not null)
                              ?? InputModule.MethodsWithBody(module).Count;

        var result = new WholeProgramCompiler(options).Protect(module);

        if (Path.GetDirectoryName(Path.GetFullPath(outputPath)) is { } directory) Directory.CreateDirectory(directory);
        result.Write(outputPath);

        new BuildReport
        {
            Result = result,
            Options = options,
            Arguments = build,
            Mark = identity.Mark,
            Input = module.Name?.ToString() ?? build.InputPath,
            MethodsWithBody = methodsWithBody
        }.Write(Console.Out);
    }
}
