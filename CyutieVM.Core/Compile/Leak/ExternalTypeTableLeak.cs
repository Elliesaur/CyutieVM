namespace CyutieVM.Core.Compile.Leak;

internal sealed class ExternalTypeTableLeak : TypeLeakReader
{
    public override TypeLeakSource Source => TypeLeakSource.ExternalTypeTable;

    public override IReadOnlySet<string> Read(ProtectedProgram program)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (_, type) in program.Externals.Types) Name(names, type.Descriptor);

        return names;
    }
}
