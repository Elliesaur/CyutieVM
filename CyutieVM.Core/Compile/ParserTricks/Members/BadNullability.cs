using System.Buffers.Binary;
using AsmResolver.PE.DotNet.Metadata.Tables;

namespace CyutieVM.Core.Compile.ParserTricks.Members;

/// <summary>
///     Gives members of the engine a nullability attribute whose value is an array of impossible length. A decompiler
///     reads that attribute of every member it shows.
/// </summary>
internal sealed class BadNullability : ImageTrick
{
    /// <summary>The runtime makes no array of this length or more.</summary>
    private const int FirstTooLong = 0x7FFFFFC8;

    /// <summary>The signature of a constructor that takes one array of <see cref="int" />.</summary>
    private static readonly byte[] Constructor = [0x20, 0x01, 0x01, 0x1D, 0x08];

    private readonly TableIndex _members;
    private readonly string _attribute;

    public BadNullability(string name, TableIndex members, string attribute)
    {
        Name = name;
        _members = members;
        _attribute = attribute;
    }

    public override string Name { get; }

    public override ParserTrickLayer Layer => ParserTrickLayer.Members;

    public override void Apply(ImageEditor image)
    {
        var type = image.AddCoreType("System.Runtime.CompilerServices", _attribute);
        var constructor = image.Add(new MemberReferenceRow(
            image.Encode(CodedIndex.MemberRefParent, TableIndex.TypeRef, type),
            image.AddString(".ctor"),
            image.AddBlob(Constructor)));

        // The value is a prolog, the length of the array and a count of named arguments.
        var value = new byte[2 + sizeof(int) + 2];
        value[0] = 1;
        BinaryPrimitives.WriteInt32LittleEndian(value.AsSpan(2), image.Random.Next(FirstTooLong, int.MaxValue));
        var encoded = image.Encode(CodedIndex.CustomAttributeType, TableIndex.MemberRef, constructor);
        var blob = image.AddBlob(value);
        foreach (var member in image.EngineTypes.SelectMany(type => MembersOf(image, type)))
        {
            var parent = image.Encode(CodedIndex.HasCustomAttribute, _members, member);
            image.Insert(new CustomAttributeRow(parent, encoded, blob), row => row.Parent);
        }
    }

    private IEnumerable<uint> MembersOf(ImageEditor image, uint type)
    {
        if (_members is TableIndex.TypeDef) return image.Attributed.Contains(type) ? [] : [type];

        var (first, end) = _members is TableIndex.Method ? image.MethodsOf(type) : image.FieldsOf(type);

        return Enumerable.Range((int)first, (int)(end - first)).Select(member => (uint)member);
    }
}
