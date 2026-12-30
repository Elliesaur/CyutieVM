using AsmResolver.DotNet;
using AsmResolver.PE.DotNet.Cil;

namespace CyutieVM.Core.Front.Analysis;

/// <summary>The default source set of console, stream, file and environment reads.</summary>
internal sealed class DefaultTaintSourceSet : ITaintSourceSet
{
    public bool TryClassify(CilInstruction instruction, out TaintSourceKind kind)
    {
        kind = default;

        if (instruction.Operand is not IMethodDescriptor callee) return false;
        if (callee.DeclaringType is not { } declaringType) return false;

        var type = declaringType.FullName;
        var name = callee.Name?.ToString() ?? string.Empty;

        switch (type)
        {
            case "System.Console" when name is "Read" or "ReadLine" or "ReadKey":
                kind = TaintSourceKind.ConsoleRead;
                return true;
            case "System.Environment"
                when name is "GetEnvironmentVariable" or "GetEnvironmentVariables" or "GetCommandLineArgs":
                kind = TaintSourceKind.EnvironmentRead;
                return true;
            case "System.IO.File" when name.StartsWith("ReadAll", StringComparison.Ordinal)
                                       || name is "OpenRead" or "OpenText":
                kind = TaintSourceKind.StreamOrFileRead;
                return true;
            case "System.IO.Stream" or "System.IO.FileStream" or "System.IO.StreamReader" or "System.IO.TextReader"
                when name.StartsWith("Read", StringComparison.Ordinal):
                kind = TaintSourceKind.StreamOrFileRead;
                return true;
            default:
                return false;
        }
    }
}
