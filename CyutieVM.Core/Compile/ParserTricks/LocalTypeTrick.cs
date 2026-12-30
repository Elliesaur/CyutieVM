using AsmResolver.PE.DotNet.Metadata.Tables;

namespace CyutieVM.Core.Compile.ParserTricks;

/// <summary>Represents a trick that writes the types of the program's own locals in another way.</summary>
internal abstract class LocalTypeTrick : ImageTrick
{
    public override void Apply(ImageEditor image)
    {
        Prepare(image);
        var rows = image.Rows<StandAloneSignatureRow>();
        for (var row = 1u; row <= rows.Count; row++)
        {
            if (image.DescribedLocals.Contains(row)) continue;

            ref var signature = ref rows.GetRowRef(row);
            if (LocalSignature.Read(image.ReadBlob(signature.Signature)) is not { } locals) continue;

            var types = locals.Types.Select(type => Rewrite(image, type) ?? type).ToList();
            if (!types.SequenceEqual(locals.Types)) signature.Signature = image.AddBlob(locals.Replace(types));
        }
    }

    /// <summary>Adds what every rewritten type shares.</summary>
    protected abstract void Prepare(ImageEditor image);

    /// <summary>Returns another encoding of the type of a local or <c>null</c> to leave it.</summary>
    protected abstract byte[]? Rewrite(ImageEditor image, byte[] type);
}
