using AsmResolver.PE.DotNet.Metadata.Tables;

namespace CyutieVM.Core.Compile.ParserTricks.Loader;

/// <summary>Adds an attribute to the module that a decompiler fails to parse when it opens the file.</summary>
internal sealed class ModuleAttribute : ImageTrick
{
    /// <summary>The signature of a constructor that takes one <see cref="object" />.</summary>
    private static readonly byte[] Constructor = [0x20, 0x01, 0x01, 0x1C];

    private readonly byte[] _value;

    public ModuleAttribute(string name, byte[] value)
    {
        Name = name;
        _value = value;
    }

    public override string Name { get; }

    public override ParserTrickLayer Layer => ParserTrickLayer.Loader;

    public override string Slot => "module-attribute";

    public override void Apply(ImageEditor image)
    {
        var type = image.AddCoreType("System.Runtime.CompilerServices", "NullableContextAttribute");
        image.AddAttribute(
            image.Encode(CodedIndex.HasCustomAttribute, TableIndex.Module, 1),
            image.Encode(CodedIndex.MemberRefParent, TableIndex.TypeRef, type),
            Constructor,
            _value);
    }
}
