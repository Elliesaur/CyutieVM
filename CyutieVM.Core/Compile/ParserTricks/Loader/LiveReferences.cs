using AsmResolver.PE.DotNet.Metadata.Tables;

namespace CyutieVM.Core.Compile.ParserTricks.Loader;

/// <summary>
///     Refers to the primitive types of the program's locals through assembly references that share one large hash. The
///     use stops the references from being dropped as unused.
/// </summary>
internal sealed class LiveReferences : LocalTypeTrick
{
    private const int Limit = 2000;
    private const int Size = 0x100000;

    private readonly Dictionary<ElementType, uint> _names = [];
    private AssemblyReferenceRow _assembly;
    private int _count;
    private uint _namespace;

    public override string Name => "live-references";

    public override ParserTrickLayer Layer => ParserTrickLayer.Loader;

    protected override void Prepare(ImageEditor image)
    {
        _count = 0;
        _namespace = image.AddString("System");
        foreach (var type in (ElementType[])[ElementType.I4, ElementType.I8, ElementType.U8, ElementType.Object])
            _names[type] = image.AddString(type switch
            {
                ElementType.I4 => nameof(Int32),
                ElementType.I8 => nameof(Int64),
                ElementType.U8 => nameof(UInt64),
                _ => nameof(Object)
            });

        _assembly = image.Rows<AssemblyReferenceRow>()[(int)image.FindCoreAssembly() - 1];
        _assembly.HashValue = image.AddBlob(new byte[Size]);
    }

    protected override byte[]? Rewrite(ImageEditor image, byte[] type)
    {
        if (type is not [var element] || _count == Limit || !_names.TryGetValue((ElementType)element, out var name))
            return null;

        _count++;
        var scope = image.Encode(
            CodedIndex.ResolutionScope, TableIndex.AssemblyRef, image.Add(_assembly));
        var reference = image.Add(new TypeReferenceRow(scope, name, _namespace));
        var kind = (ElementType)element == ElementType.Object ? ElementType.Class : ElementType.ValueType;

        return [(byte)kind, .. image.EncodeType(TableIndex.TypeRef, reference)];
    }
}
