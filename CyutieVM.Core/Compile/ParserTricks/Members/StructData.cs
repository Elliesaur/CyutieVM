using System.Numerics;
using AsmResolver.PE.DotNet.Metadata.Tables;

namespace CyutieVM.Core.Compile.ParserTricks.Members;

/// <summary>
///     Types the static data of the program by plain structs whose size only the type loader computes. A writer that
///     takes the size from a layout row finds none and leaves the data out.
/// </summary>
internal sealed class StructData : ImageTrick
{
    private const byte Field = 0x06;

    public override string Name => "struct-data";

    public override ParserTrickLayer Layer => ParserTrickLayer.Members;

    public override void Apply(ImageEditor image)
    {
        var types = image.Rows<TypeDefinitionRow>();
        var sizes = image.Rows<ClassLayoutRow>()
            .Where(layout => layout.ClassSize > 0 && IsEmpty(image, layout.Parent))
            .ToDictionary(layout => layout.Parent, layout => layout.ClassSize);

        var data = image.Rows<FieldRvaRow>().Select(row => row.Field).ToList();
        var shapes = new Shapes(image);
        var fields = image.Rows<FieldDefinitionRow>();
        foreach (var number in data)
        {
            var content = image.ReadBlob(fields[(int)number - 1].Signature);
            if (content is not [Field, (byte)ElementType.ValueType, ..]) continue;

            var at = 2;
            var coded = ImageEditor.Decompress(content, ref at);
            var type = image.Tables.GetIndexEncoder(CodedIndex.TypeDefOrRef).DecodeIndex((uint)coded);
            if (type.Table != TableIndex.TypeDef || !sizes.TryGetValue(type.Rid, out var size)) continue;

            var field = fields[(int)number - 1];
            fields[(int)number - 1] = new FieldDefinitionRow(
                field.Attributes, field.Name, image.AddBlob(shapes.OfSize(size)));
        }
    }

    private static bool IsEmpty(ImageEditor image, uint type)
    {
        var (first, end) = image.FieldsOf(type);

        return first == end;
    }

    /// <summary>
    ///     The structs added so far. A struct with a power of two as its size contains two of half that size. Any other
    ///     contains one of each power that adds up to its size.
    /// </summary>
    private sealed class Shapes
    {
        private const uint GuidSize = 16;

        /// <summary>
        ///     The runtime rounds the size of a struct that contains a <see cref="Guid" /> up to a multiple of this.
        /// </summary>
        private const uint GuidAlignment = 4;

        private readonly ImageEditor _image;
        private readonly Dictionary<(uint Size, bool HasGuid), byte[]> _signatures = [];
        private readonly uint _valueType;

        public Shapes(ImageEditor image)
        {
            _image = image;
            _valueType = image.Encode(
                CodedIndex.TypeDefOrRef, TableIndex.TypeRef, image.AddCoreType("System", "ValueType"));

            // The size of a struct of another assembly is known only to a reader that has the assembly too.
            _signatures[(GuidSize, true)] =
            [
                (byte)ElementType.ValueType,
                .. image.EncodeType(TableIndex.TypeRef, image.AddCoreType("System", nameof(Guid)))
            ];
        }

        public byte[] OfSize(uint size)
        {
            return [Field, .. TypeOfSize(size, size % GuidAlignment == 0)];
        }

        private byte[] TypeOfSize(uint size, bool hasGuid)
        {
            if (_signatures.TryGetValue((size, hasGuid), out var known)) return known;

            List<byte[]> parts = [];
            if (size == 1)
                parts.Add([(byte)ElementType.U1]);
            else if (BitOperations.IsPow2(size))
                parts.AddRange([TypeOfSize(size / 2, hasGuid), TypeOfSize(size / 2, hasGuid)]);
            else
                for (var left = size; left > 0; left &= left - 1)
                    parts.Add(TypeOfSize(left & ~(left - 1), hasGuid));

            var type = Add(parts);
            _signatures[(size, hasGuid)] = type;

            return type;
        }

        private byte[] Add(IReadOnlyList<byte[]> parts)
        {
            var row = _image.Add(new TypeDefinitionRow(
                TypeAttributes.Sealed | TypeAttributes.SequentialLayout,
                _image.AddName(),
                0,
                _valueType,
                (uint)_image.Rows<FieldDefinitionRow>().Count + 1,
                (uint)_image.Rows<MethodDefinitionRow>().Count + 1));

            foreach (var part in parts)
                _image.Add(new FieldDefinitionRow(
                    FieldAttributes.Public, _image.AddName(), _image.AddBlob([Field, .. part])));

            return [(byte)ElementType.ValueType, .. _image.EncodeType(TableIndex.TypeDef, row)];
        }
    }
}
