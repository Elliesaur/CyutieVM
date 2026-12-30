using System.Runtime.Loader;
using AsmResolver.DotNet;
using AsmResolver.DotNet.Cloning;

namespace CyutieVM.Tests;

/// <summary>A class of this assembly in a module of its own that a test changes and runs.</summary>
internal sealed class SampleModule : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("cyutievm-sample-");
    private readonly AssemblyLoadContext _context = new("sample", isCollectible: true);
    private readonly string _name;

    /// <summary>Takes the named static methods of a class or all of them if none is named.</summary>
    public SampleModule(Type sample, params string[] names)
    {
        _name = sample.Name;
        var source = ModuleDefinition.FromFile(sample.Assembly.Location)
            .GetAllTypes().Single(type => type.MetadataToken.ToInt32() == sample.MetadataToken);
        var written = new ModuleDefinition(
            $"{_name}.dll", (AssemblyReference)source.DeclaringModule!.CorLibTypeFactory.CorLibScope);
        new AssemblyDefinition(_name, new Version(1, 0)).Modules.Add(written);
        var type = new MemberCloner(written).Include(source).Clone().ClonedTopLevelTypes.Single();
        type.Namespace = null;
        type.IsPublic = true;
        foreach (var method in type.Methods.ToArray())
            if (names.Length > 0 && !names.Contains(method.Name?.Value))
                type.Methods.Remove(method);

        written.TopLevelTypes.Add(type);

        // Written and read back because the tokens of a new module are not set.
        var path = Path.Combine(_folder.FullName, "source.dll");
        written.Write(path);
        Module = ModuleDefinition.FromFile(path);
    }

    public ModuleDefinition Module { get; }

    public IEnumerable<MethodDefinition> Methods =>
        Module.GetAllTypes().Single(type => type.Name == _name).Methods.Where(method => method.IsStatic);

    public Type Load(Action<string> write)
    {
        var path = Path.Combine(_folder.CreateSubdirectory("written").FullName, $"{_name}.dll");
        write(path);

        return _context.LoadFromAssemblyPath(path).GetType(_name, throwOnError: true)!;
    }

    public void Dispose()
    {
        _context.Unload();
        _folder.Delete(recursive: true);
    }
}
