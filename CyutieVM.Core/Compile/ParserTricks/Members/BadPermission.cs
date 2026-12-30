using AsmResolver.PE.DotNet.Metadata.Tables;

namespace CyutieVM.Core.Compile.ParserTricks.Members;

/// <summary>Adds a permission set to an unused type that names an attribute no reader can parse.</summary>
internal sealed class BadPermission : ImageTrick
{
    /// <summary>A permission set with one attribute. Its type name is a lone open bracket.</summary>
    private static readonly byte[] Permissions = [0x2E, 0x01, 0x02, (byte)'A', (byte)'[', 0x01, 0x00];

    public override string Name => "bad-permission";

    public override ParserTrickLayer Layer => ParserTrickLayer.Members;

    public override void Apply(ImageEditor image)
    {
        var owner = image.Encode(CodedIndex.HasDeclSecurity, TableIndex.TypeDef, image.AddType());
        image.Insert(
            new SecurityDeclarationRow(SecurityAction.PermitOnly, owner, image.AddBlob(Permissions)),
            row => row.Parent);
    }
}
