using AsmResolver.PE.DotNet.Metadata.Tables;

namespace CyutieVM.Core.Compile.ParserTricks.Loader;

/// <summary>Adds a target framework attribute that a reader fails to parse when it opens the file.</summary>
internal sealed class TargetFramework : ImageTrick
{
    /// <summary>The signature of a constructor that takes one string.</summary>
    private static readonly byte[] Constructor = [0x20, 0x01, 0x01, 0x0E];

    private readonly byte[] _value;

    public TargetFramework(string name, byte[] value)
    {
        Name = name;
        _value = value;
    }

    public override string Name { get; }

    public override ParserTrickLayer Layer => ParserTrickLayer.Loader;

    public override string Slot => "target-framework";

    public override void Apply(ImageEditor image)
    {
        var type = image.AddCoreType("System.Runtime.Versioning", "TargetFrameworkAttribute");
        image.AddAttribute(
            image.Encode(CodedIndex.HasCustomAttribute, TableIndex.Assembly, 1),
            image.Encode(CodedIndex.MemberRefParent, TableIndex.TypeRef, type),
            Constructor,
            _value);
    }
}
