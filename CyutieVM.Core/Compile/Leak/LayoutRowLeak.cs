namespace CyutieVM.Core.Compile.Leak;

internal sealed class LayoutRowLeak : TypeLeakReader
{
    public override TypeLeakSource Source => TypeLeakSource.LayoutRow;

    public override IReadOnlySet<string> Read(ProtectedProgram program)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var type in program.Module.GetAllTypes())
        {
            if (type.ClassLayout is null && type.Fields.All(field => field.FieldOffset is null)) continue;

            Name(names, type);
            foreach (var field in type.Fields) Name(names, field.Signature?.FieldType);
        }

        return names;
    }
}
