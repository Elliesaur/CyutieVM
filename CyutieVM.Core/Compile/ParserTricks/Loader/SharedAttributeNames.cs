using AsmResolver.PE.DotNet.Metadata.Tables;

namespace CyutieVM.Core.Compile.ParserTricks.Loader;

/// <summary>Adds attributes to the assembly whose types are named by the tails of one long name.</summary>
internal sealed class SharedAttributeNames : ImageTrick
{
    private const int Count = 4000;
    private const int Length = 1000000;

    /// <summary>The signature of a constructor with no parameters.</summary>
    private static readonly byte[] Constructor = [0x20, 0x00, 0x01];

    public override string Name => "shared-attribute-names";

    public override ParserTrickLayer Layer => ParserTrickLayer.Loader;

    public override bool KeepsReflection => false;

    public override void Apply(ImageEditor image)
    {
        var owner = image.Encode(CodedIndex.HasCustomAttribute, TableIndex.Assembly, 1);
        var scope = image.Encode(CodedIndex.ResolutionScope, TableIndex.AssemblyRef, image.FindCoreAssembly());
        var constructor = image.AddString(".ctor");
        var signature = image.AddBlob(Constructor);
        var value = image.AddBlob([1, 0, 0, 0]);
        var name = image.AddString(new string('n', Length));
        for (var at = 0u; at < Count; at++)
        {
            var type = image.Add(new TypeReferenceRow(scope, name + at, 0));
            var method = image.Add(new MemberReferenceRow(
                image.Encode(CodedIndex.MemberRefParent, TableIndex.TypeRef, type), constructor, signature));
            image.Insert(
                new CustomAttributeRow(
                    owner, image.Encode(CodedIndex.CustomAttributeType, TableIndex.MemberRef, method), value),
                row => row.Parent);
        }
    }
}
