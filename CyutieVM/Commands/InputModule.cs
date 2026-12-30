using AsmResolver.DotNet;
using CyutieVM.CommandLine;

namespace CyutieVM.Commands;

internal static class InputModule
{
    public static ModuleDefinition Read(string path)
    {
        try
        {
            return ModuleDefinition.FromFile(path);
        }
        catch (Exception unreadable) when (unreadable is BadImageFormatException or EndOfStreamException)
        {
            throw new CommandException($"'{path}' is not a .NET assembly.");
        }
    }

    /// <summary>Lists the methods a build tries to virtualize. Compiler generated types are left out.</summary>
    public static IReadOnlyList<MethodDefinition> MethodsWithBody(ModuleDefinition module)
    {
        return
        [
            .. module.GetAllTypes()
                .Where(type => !type.IsModuleType && type.Name?.ToString() is { Length: > 0 } name && name[0] != '<')
                .SelectMany(type => type.Methods)
                .Where(method => method.CilMethodBody is not null)
        ];
    }
}
