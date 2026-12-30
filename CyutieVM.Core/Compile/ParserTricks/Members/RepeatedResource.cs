using System.Text;
using AsmResolver;
using AsmResolver.DotNet;
using AsmResolver.PE.DotNet.Metadata.Tables;

namespace CyutieVM.Core.Compile.ParserTricks.Members;

/// <summary>
///     Adds a resource with thousands of elements that share one long text. A library decodes the text again for each
///     of them.
/// </summary>
internal sealed class RepeatedResource : ImageTrick
{
    private const uint Magic = 0xBEEFCACE;
    private const int HeaderVersion = 1;
    private const int FormatVersion = 2;
    private const int Alignment = 8;
    private const int OwnTypes = 0;
    private const byte TextElement = 1;

    private const string Reader =
        "System.Resources.ResourceReader, mscorlib, Version=4.0.0.0, Culture=neutral, PublicKeyToken=b77a5c561934e089";

    private const string Set = "System.Resources.RuntimeResourceSet";

    // The time to read the resource grows with elements times text. Its size only grows with their sum.
    private const int FewestElements = 30000;
    private const int MostElements = 34000;
    private const int ShortestText = 240000;
    private const int LongestText = 272000;

    /// <summary>The first of the bytes that never occur in UTF-8. They take the longest to decode.</summary>
    private const int FirstInvalid = 0xF8;

    public override string Name => "repeated-resource";

    public override ParserTrickLayer Layer => ParserTrickLayer.Members;

    public override void Prepare(ModuleEditor module)
    {
        // A decompiler would write out every element of a resource whose name ends in .resources.
        var name = module.DrawName(module.FindOwners()[0].Name!.ToString());
        module.Module.Resources.Insert(0, new ManifestResource(
            name, ManifestResourceAttributes.Private, new DataSegment(Write(name, module.Random))));
    }

    public override void Apply(ImageEditor image)
    {
        image.OfferBytes(facts => facts.Row(new MetadataToken(TableIndex.ManifestResource, 1)));
    }

    private static byte[] Write(string name, Random random)
    {
        var count = random.Next(FewestElements, MostElements);
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write(Magic);
        writer.Write(HeaderVersion);

        // The length of each name takes one byte.
        writer.Write(Reader.Length + Set.Length + 2);
        writer.Write(Reader);
        writer.Write(Set);
        writer.Write(FormatVersion);
        writer.Write(count);
        writer.Write(OwnTypes);
        while (stream.Position % Alignment != 0) writer.Write((byte)0);

        var hashes = new byte[count * sizeof(int)];
        random.NextBytes(hashes);
        writer.Write(hashes);

        // All elements share one entry. It is the length of a name, the name and the place of a value.
        writer.Write(new byte[count * sizeof(int)]);
        byte[] entry = [sizeof(char), .. Encoding.Unicode.GetBytes(name[..1]), 0, 0, 0, 0];
        writer.Write((int)stream.Position + sizeof(int) + entry.Length);
        writer.Write(entry);

        var text = new byte[random.Next(ShortestText, LongestText)];
        for (var at = 0; at < text.Length; at++) text[at] = (byte)random.Next(FirstInvalid, byte.MaxValue + 1);
        writer.Write(TextElement);
        writer.Write7BitEncodedInt(text.Length);
        writer.Write(text);

        return stream.ToArray();
    }
}
