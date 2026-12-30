using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;

namespace CyutieVM.Core.Compile.Leak;

/// <summary>Reads the types one part of an artifact exposes.</summary>
internal abstract class TypeLeakReader
{
    public static IReadOnlyList<TypeLeakReader> All { get; } =
    [
        new HostCallSignatureLeak(),
        new ExternalTypeTableLeak(),
        new SurvivingBodyLeak(),
        new LayoutRowLeak()
    ];

    public abstract TypeLeakSource Source { get; }

    public static TypeLeak Of(ProtectedProgram program)
    {
        Dictionary<TypeLeakSource, IReadOnlySet<string>> bySource = [];
        foreach (var reader in All) bySource[reader.Source] = reader.Read(program);

        return new TypeLeak { BySource = bySource };
    }

    public abstract IReadOnlySet<string> Read(ProtectedProgram program);

    /// <summary>Adds the names of a type and of everything it is built from.</summary>
    protected static void Name(ISet<string> into, TypeSignature? type)
    {
        switch (type)
        {
            case null:
                return;
            case GenericInstanceTypeSignature constructed:
                into.Add(constructed.GenericType.FullName);
                foreach (var argument in constructed.TypeArguments) Name(into, argument);
                return;
            case TypeSpecificationSignature specification:
                Name(into, specification.BaseType);
                return;
            default:
                into.Add(type.FullName);
                return;
        }
    }

    protected static void Name(ISet<string> into, ITypeDescriptor? type)
    {
        switch (type)
        {
            case null:
                return;
            case TypeSignature signature:
                Name(into, signature);
                return;
            case TypeSpecification specification:
                Name(into, specification.Signature);
                return;
            default:
                into.Add(type.FullName);
                return;
        }
    }
}
