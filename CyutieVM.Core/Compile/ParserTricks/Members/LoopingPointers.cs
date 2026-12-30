using AsmResolver.PE.DotNet.Metadata.Tables;

namespace CyutieVM.Core.Compile.ParserTricks.Members;

/// <summary>Turns the native integers of the program's locals into pointers to a type made of itself.</summary>
internal sealed class LoopingPointers : LocalTypeTrick
{
    private byte[] _pointer = [];

    public override string Name => "looping-pointers";

    public override ParserTrickLayer Layer => ParserTrickLayer.Members;

    protected override void Prepare(ImageEditor image)
    {
        var self = image.EncodeType(TableIndex.TypeSpec, (uint)image.Rows<TypeSpecificationRow>().Count + 1);
        _pointer = [(byte)ElementType.Ptr, (byte)ElementType.Class, .. self];
        image.AddTypeSpecification(_pointer);
    }

    protected override byte[]? Rewrite(ImageEditor image, byte[] type)
    {
        return type is [(byte)ElementType.I] ? _pointer : null;
    }
}
