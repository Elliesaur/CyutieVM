using AsmResolver.DotNet;
using CyutieVM.Core.Front.Metadata;
using Xunit;

namespace CyutieVM.Tests;

public sealed class ReferencedLibrariesTests
{
    [Theory]
    [InlineData("../outside/Library", null)]
    [InlineData("/outside/Library", null)]
    [InlineData(@"\\host\share\Library", null)]
    [InlineData("C:Library", null)]
    [InlineData("..", null)]
    [InlineData("Library", "../outside")]
    public void ALibraryNamedByAPathIsRefused(string name, string? culture)
    {
        var module = new ModuleDefinition("Program", KnownCorLibs.SystemRuntime_v10_0_0_0);
        module.AssemblyReferences.Add(new AssemblyReference(name, new Version(1, 0)) { Culture = culture });

        Assert.Throws<NotSupportedException>(() => ReferencedLibraries.Of(module));
    }

    [Fact]
    public void AModuleFileNamedByAPathIsRefused()
    {
        var module = new ModuleDefinition("Program", KnownCorLibs.SystemRuntime_v10_0_0_0);
        new AssemblyDefinition("Program", new Version(1, 0)).Modules.Add(module);
        module.FileReferences.Add(new FileReference("../outside.netmodule", default));

        Assert.Throws<NotSupportedException>(() => ReferencedLibraries.Of(module));
    }

    [Fact]
    public void ALibraryIsNoFrameworkAssembly()
    {
        var program = ModuleDefinition.FromFile(typeof(ReferencedLibrariesTests).Assembly.Location);

        var names = ReferencedLibraries.Of(program).Modules
            .Select(module => module.Assembly!.Name!.ToString())
            .ToList();

        Assert.Contains("CyutieVM.Core", names);
        Assert.DoesNotContain("System.Runtime", names);
    }
}
