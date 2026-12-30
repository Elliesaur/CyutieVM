using System.Buffers.Binary;
using AsmResolver;
using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Compile.Shaping.Engine;
using TypeAttributes = AsmResolver.PE.DotNet.Metadata.Tables.TypeAttributes;

namespace CyutieVM.Core.Compile;

/// <summary>Writes the mark and the nonce of a build without encryption.</summary>
internal static class Watermark
{
    private const string MarkName = RuntimeRenamer.Marker + "mark";

    private const string Home = RuntimeRenamer.Marker;

    /// <summary>
    ///     Returns the watermark an artifact publishes with the signature and the mark's canonical salt. A licensed
    ///     build adds the licensee's signature and certificate. Each part is length prefixed.
    /// </summary>
    public static byte[] Publish(KeySchedule keys, Licence? licence)
    {
        using var laid = new MemoryStream();
        laid.Write(KeySchedule.Signature);
        laid.Write(keys.Mark.ToSalt());
        if (licence is not null)
        {
            WriteLengthPrefixed(laid, licence.Sign(keys.Mark));
            WriteLengthPrefixed(laid, licence.Certificate.RawData);
        }

        return laid.ToArray();
    }

    public static (Mark Mark, byte[]? Signature, byte[]? Certificate)? Read(ModuleDefinition artifact)
    {
        if (artifact.GetAllTypes().SelectMany(type => type.Fields).FirstOrDefault(IsWatermark)?.FieldRva is not { } data)
            return null;

        ReadOnlySpan<byte> published = data.WriteIntoArray();
        if (!published.StartsWith(KeySchedule.Signature)) return null;

        var rest = published[KeySchedule.Signature.Length..];
        var mark = Mark.FromSalt(rest, out var consumed);
        rest = rest[consumed..];
        if (rest.IsEmpty) return (mark, null, null);

        var signature = Field(ref rest);
        return (mark, signature, Field(ref rest));
    }

    private static void WriteLengthPrefixed(Stream laid, ReadOnlySpan<byte> field)
    {
        Span<byte> length = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(length, field.Length);
        laid.Write(length);
        laid.Write(field);
    }

    private static byte[] Field(ref ReadOnlySpan<byte> rest)
    {
        var length = BinaryPrimitives.ReadInt32BigEndian(rest);
        var field = rest.Slice(4, length).ToArray();
        rest = rest[(4 + length)..];

        return field;
    }

    public static bool IsWatermark(FieldDefinition? field)
    {
        return field?.Name?.ToString() == MarkName;
    }

    /// <summary>Determines whether a type is the watermark's own type or the type of its field.</summary>
    public static bool IsWatermarkType(TypeDefinition? type)
    {
        if (type is null) return false;

        return type.Name?.ToString() == MarkName
               || (type.Namespace?.ToString() == Home && type.Name?.ToString() == Home);
    }

    /// <summary>
    ///     Writes a watermark onto a type that ships and returns the field. The eraser must keep that type.
    /// </summary>
    public static FieldDefinition Place(TypeDefinition owner, ReadOnlySpan<byte> watermark)
    {
        var module = owner.DeclaringModule
                     ?? throw new ArgumentException("The type is not part of a module.", nameof(owner));

        var home = HomeIn(module);
        var laid = watermark.ToArray();

        // There is one field however many engines a build emits. A level's schedule draws its own nonce. The artifact's
        // own engine is written last and the published nonce is therefore that of the build.
        foreach (var current in home.Fields)
            if (current.Name?.ToString() == MarkName)
            {
                current.FieldRva = new DataSegment(laid);

                return current;
            }

        var shape = new TypeDefinition(
            null,
            MarkName,
            TypeAttributes.NestedPrivate | TypeAttributes.Sealed | TypeAttributes.ExplicitLayout,
            module.DefaultImporter.ImportType(typeof(ValueType)))
        {
            ClassLayout = new ClassLayout(1, (uint)laid.Length)
        };
        home.NestedTypes.Add(shape);

        var field = new FieldDefinition(
            MarkName,
            FieldAttributes.Assembly | FieldAttributes.Static | FieldAttributes.InitOnly,
            new FieldSignature(shape.ToTypeSignature()))
        {
            FieldRva = new DataSegment(laid),
            HasFieldRva = true
        };
        home.Fields.Add(field);

        return field;
    }

    private static TypeDefinition HomeIn(ModuleDefinition module)
    {
        foreach (var current in module.TopLevelTypes)
            if (current.Namespace?.ToString() == Home && current.Name?.ToString() == Home)
                return current;

        var home = new TypeDefinition(
            Home,
            Home,
            TypeAttributes.NotPublic | TypeAttributes.Abstract | TypeAttributes.Sealed,
            module.DefaultImporter.ImportType(typeof(object)));
        module.TopLevelTypes.Add(home);

        return home;
    }
}
