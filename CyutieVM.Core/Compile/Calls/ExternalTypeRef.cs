namespace CyutieVM.Core.Compile.Calls;

/// <summary>Identifies a framework type the program tests against by metadata names.</summary>
internal sealed record ExternalTypeRef(
    string? AssemblyName,
    string FullName,
    string TypeArgumentSignature = "")
{
    public IReadOnlyList<string> TypeArgumentNames =>
        TypeArgumentSignature.Length == 0
            ? []
            : TypeArgumentSignature.Split(ExternalMethodRef.ParameterSeparator);

    public override string ToString()
    {
        return TypeArgumentSignature.Length == 0 ? FullName : $"{FullName}<{TypeArgumentSignature}>";
    }
}
