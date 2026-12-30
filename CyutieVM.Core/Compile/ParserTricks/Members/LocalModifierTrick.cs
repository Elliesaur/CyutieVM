using AsmResolver.PE.DotNet.Metadata.Tables;

namespace CyutieVM.Core.Compile.ParserTricks.Members;

/// <summary>
///     Puts custom modifiers on the locals of the program. The runtime skips them and a reader resolves them.
/// </summary>
internal abstract class LocalModifierTrick : ImageTrick
{
    private const byte LocalSignature = 0x07;

    public override ParserTrickLayer Layer => ParserTrickLayer.Members;

    /// <summary>Gets whether every method with locals takes the modifiers instead of one random method.</summary>
    protected virtual bool EveryMethod => false;

    public override void Apply(ImageEditor image)
    {
        var rows = image.Rows<StandAloneSignatureRow>();
        var locals = Enumerable.Range(1, rows.Count)
            .Where(row => image.ReadBlob(rows[row - 1].Signature) is [LocalSignature, ..])
            .Select(row => (uint)row)
            .Where(row => !image.DescribedLocals.Contains(row))
            .ToList();
        if (locals.Count == 0) return;

        if (!EveryMethod) locals = [locals[image.Random.Next(locals.Count)]];

        var modifiers = CreateModifiers(image);
        foreach (var row in locals)
        {
            ref var signature = ref rows.GetRowRef(row);
            var content = image.ReadBlob(signature.Signature);
            var types = content[1] < 0x80 ? 2 : 3;
            signature.Signature = image.AddBlob([.. content[..types], .. modifiers, .. content[types..]]);
            image.Offer(new MetadataToken(TableIndex.StandAloneSig, row));
        }
    }

    /// <summary>Adds the types the modifiers refer to and returns the modifiers.</summary>
    protected abstract byte[] CreateModifiers(ImageEditor image);
}
