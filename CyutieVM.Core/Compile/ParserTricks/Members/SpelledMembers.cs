using System.Numerics;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Compile.Shaping.Engine;

namespace CyutieVM.Core.Compile.ParserTricks.Members;

/// <summary>
///     Gives members of the engine that share a signature one name. Only custom modifiers tell them apart. A reader
///     that drops the modifiers binds them all to one member.
/// </summary>
internal sealed class SpelledMembers : ImageTrick
{
    private const int Group = 8;

    private const byte Field = 0x06;

    public override string Name => "spelled-members";

    public override ParserTrickLayer Layer => ParserTrickLayer.Members;

    public override void Apply(ImageEditor image)
    {
        byte[][] modifiers =
        [
            image.EncodeType(TableIndex.TypeRef, image.AddCoreType("System", "UInt64")),
            image.EncodeType(TableIndex.TypeRef, image.AddCoreType("System", "Int64"))
        ];

        Dictionary<MetadataToken, MetadataToken> references = [];
        foreach (var owner in FindOwners(image))
        {
            foreach (var members in FindMethods(image, owner))
                SpellMethods(image, owner, members, modifiers, references);

            foreach (var members in FindFields(image, owner))
                SpellFields(image, owner, members, modifiers, references);
        }

        image.Redirect(references);
    }

    // The program cannot name a member of the types in the namespace of the build.
    private static IEnumerable<uint> FindOwners(ImageEditor image)
    {
        var types = image.Rows<TypeDefinitionRow>();
        var enclosing = image.Rows<NestedClassRow>()
            .ToDictionary(row => row.NestedClass, row => row.EnclosingClass);

        var coded = image.Tables.GetIndexEncoder(CodedIndex.TypeDefOrRef);
        var owners = image.Tables.GetIndexEncoder(CodedIndex.TypeOrMethodDef);
        var left = image.Rows<GenericParameterRow>()
            .Select(row => owners.DecodeIndex(row.Owner))
            .Where(owner => owner.Table == TableIndex.TypeDef)
            .Select(owner => owner.Rid)
            .ToHashSet();

        // A reference may name a member through a derived type. A type with derived types keeps its names.
        left.UnionWith(types
            .Select(row => coded.DecodeIndex(row.Extends))
            .Where(parent => parent.Table == TableIndex.TypeDef)
            .Select(parent => parent.Rid));

        for (var type = 1u; type <= types.Count; type++)
        {
            var outer = type;
            while (enclosing.TryGetValue(outer, out var next)) outer = next;

            if (!left.Contains(type) && image.ReadString(types[(int)outer - 1].Namespace) == RuntimeRenamer.Marker)
                yield return type;
        }
    }

    private static IEnumerable<uint[]> FindMethods(ImageEditor image, uint owner)
    {
        const MethodAttributes bound = MethodAttributes.Virtual | MethodAttributes.SpecialName
                                       | MethodAttributes.RuntimeSpecialName | MethodAttributes.PInvokeImpl;
        var methods = image.Rows<MethodDefinitionRow>();
        var (first, end) = image.MethodsOf(owner);
        List<(uint Number, string Signature)> found = [];
        for (var number = first; number < end; number++)
        {
            var row = methods[(int)number - 1];
            if ((row.Attributes & bound) != 0 || !IsHidden((int)row.Attributes) || row.ImplAttributes != 0
                || image.Decoys.Contains(number)) continue;

            // Generic and variable argument methods are referred to in other ways too.
            var signature = image.ReadBlob(row.Signature);
            if ((signature[0] & 0x1F) == 0) found.Add((number, Convert.ToHexString(signature)));
        }

        return Gather(found);
    }

    private static IEnumerable<uint[]> FindFields(ImageEditor image, uint owner)
    {
        const FieldAttributes bound = FieldAttributes.Literal | FieldAttributes.SpecialName
                                      | FieldAttributes.RuntimeSpecialName;
        var fields = image.Rows<FieldDefinitionRow>();
        var (first, end) = image.FieldsOf(owner);
        List<(uint Number, string Signature)> found = [];
        for (var number = first; number < end; number++)
        {
            var row = fields[(int)number - 1];
            if ((row.Attributes & bound) == 0 && IsHidden((int)row.Attributes))
                found.Add((number, Convert.ToHexString(image.ReadBlob(row.Signature))));
        }

        return Gather(found);
    }

    // Methods and fields number their access the same way.
    private static bool IsHidden(int attributes)
    {
        return (attributes & (int)MethodAttributes.MemberAccessMask) <= (int)MethodAttributes.Assembly;
    }

    private static IEnumerable<uint[]> Gather(IEnumerable<(uint Number, string Signature)> members)
    {
        return members
            .GroupBy(member => member.Signature, member => member.Number)
            .SelectMany(alike => alike.Chunk(Group))
            .Where(group => group.Length > 1)
            .ToList();
    }

    private static void SpellMethods(
        ImageEditor image, uint owner, uint[] members, byte[][] modifiers,
        Dictionary<MetadataToken, MetadataToken> references)
    {
        var methods = image.Rows<MethodDefinitionRow>();
        var name = methods[(int)members[0] - 1].Name;
        for (var at = 0; at < members.Length; at++)
        {
            ref var row = ref methods.GetRowRef(members[at]);
            var content = image.ReadBlob(row.Signature);

            // The modifiers go on the result type that follows the number of parameters.
            var result = 1;
            ImageEditor.Decompress(content, ref result);
            row.Name = name;
            row.Signature = image.AddBlob(Spell(content, result, at, modifiers));
            references[new MetadataToken(TableIndex.Method, members[at])] =
                image.Refer(owner, name, row.Signature);
        }
    }

    private static void SpellFields(
        ImageEditor image, uint owner, uint[] members, byte[][] modifiers,
        Dictionary<MetadataToken, MetadataToken> references)
    {
        var fields = image.Rows<FieldDefinitionRow>();
        var name = fields[(int)members[0] - 1].Name;
        for (var at = 0; at < members.Length; at++)
        {
            var row = fields[(int)members[at] - 1];
            var content = image.ReadBlob(row.Signature);
            if (content is not [Field, ..])
                throw new InvalidOperationException("A field has a signature of another kind.");

            var signature = image.AddBlob(Spell(content, 1, at, modifiers));
            fields[(int)members[at] - 1] = new FieldDefinitionRow(row.Attributes, name, signature);
            references[new MetadataToken(TableIndex.Field, members[at])] = image.Refer(owner, name, signature);
        }
    }

    // The number of a member in its group is written in binary with one optional modifier for each digit.
    private static byte[] Spell(byte[] signature, int type, int number, byte[][] modifiers)
    {
        List<byte> written = [.. signature[..type]];
        for (var digit = BitOperations.Log2((uint)number); number > 0 && digit >= 0; digit--)
        {
            written.Add((byte)ElementType.CModOpt);
            written.AddRange(modifiers[(number >> digit) & 1]);
        }

        written.AddRange(signature[type..]);

        return [.. written];
    }
}
