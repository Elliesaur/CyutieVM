namespace CyutieVM.Core.Compile.Leak;

internal sealed class HostCallSignatureLeak : TypeLeakReader
{
    public override TypeLeakSource Source => TypeLeakSource.HostCallSignature;

    public override IReadOnlySet<string> Read(ProtectedProgram program)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (_, call) in program.Externals.Calls)
        {
            var reference = call.Reference;
            names.Add(reference.DeclaringTypeFullName);
            foreach (var parameter in reference.ParameterTypeNames) names.Add(parameter);
            foreach (var argument in reference.TypeArgumentNames) names.Add(argument);

            if (call.Descriptor?.Signature is { } signature) Name(names, signature.ReturnType);
        }

        return names;
    }
}
