using AsmResolver.PE.DotNet.Metadata.Tables;

namespace CyutieVM.Core.Compile.ParserTricks.Members;

/// <summary>Adds an attribute that a reader fails to decode to a type nothing uses.</summary>
internal sealed class UnusedAttribute : ImageTrick
{
    private readonly Func<ImageEditor, byte[]> _constructor;
    private readonly byte[] _value;

    public UnusedAttribute(string name, byte[] constructor, byte[] value)
        : this(name, _ => constructor, value)
    {
    }

    public UnusedAttribute(
        string name, Func<ImageEditor, byte[]> constructor, byte[] value, bool keepsReflection = true)
    {
        Name = name;
        KeepsReflection = keepsReflection;
        _constructor = constructor;
        _value = value;
    }

    public override string Name { get; }

    public override ParserTrickLayer Layer => ParserTrickLayer.Members;

    public override bool KeepsReflection { get; }

    public override void Apply(ImageEditor image)
    {
        var owner = image.AddType();
        image.AddAttribute(
            image.Encode(CodedIndex.HasCustomAttribute, TableIndex.TypeDef, owner),
            image.Encode(CodedIndex.MemberRefParent, TableIndex.TypeRef, image.AddMissingType()),
            _constructor(image),
            _value);
    }
}
