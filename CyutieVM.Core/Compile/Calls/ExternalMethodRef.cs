namespace CyutieVM.Core.Compile.Calls;

/// <summary>Identifies a framework method the program calls by metadata names.</summary>
internal sealed record ExternalMethodRef(
    string? AssemblyName,
    string DeclaringTypeFullName,
    string MethodName,
    string ParameterSignature,
    bool IsConstructor,
    bool IsInstance,
    string TypeArgumentSignature = "",
    string MethodTypeArgumentSignature = "",
    string HostOperandSignature = "",
    string DistinguishedSignature = "",
    bool Directly = false)
{
    public const char ParameterSeparator = '|';

    public IReadOnlyList<string> ParameterTypeNames =>
        ParameterSignature.Length == 0
            ? []
            : ParameterSignature.Split(ParameterSeparator);

    public IReadOnlyList<string> TypeArgumentNames =>
        TypeArgumentSignature.Length == 0
            ? []
            : TypeArgumentSignature.Split(ParameterSeparator);

    public IReadOnlyList<string> MethodTypeArgumentNames =>
        MethodTypeArgumentSignature.Length == 0
            ? []
            : MethodTypeArgumentSignature.Split(ParameterSeparator);

    public IReadOnlyList<bool> DistinguishedArguments
    {
        get
        {
            var told = new bool[ArgCount];
            if (DistinguishedSignature.Length == 0) return told;

            foreach (var at in DistinguishedSignature.Split(ParameterSeparator))
                told[int.Parse(at, System.Globalization.CultureInfo.InvariantCulture)] = true;

            return told;
        }
    }

    public int ArgCount => ParameterTypeNames.Count + (IsInstance ? 1 : 0);

    public override string ToString()
    {
        var arguments = TypeArgumentSignature.Length == 0 ? "" : $"<{TypeArgumentSignature}>";
        return $"{DeclaringTypeFullName}{arguments}::{MethodName}({ParameterSignature})";
    }
}
