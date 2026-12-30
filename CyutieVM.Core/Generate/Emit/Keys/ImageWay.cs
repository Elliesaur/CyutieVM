namespace CyutieVM.Core.Generate.Emit.Keys;

/// <summary>Names a way of reading the assembly. Each is a method of the kept class that reads it.</summary>
internal enum ImageWay
{
    FieldRecord,
    Descriptor,
    ModulePointer,
    AssemblyPointer,
    Mappings,
    ProcessMemory,
    Location,
    QualifiedName,
    ListedAssemblies,
    BundleProbe,
    OpenFiles
}
