using AsmResolver;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;

namespace CyutieVM.Core.Compile.ParserTricks.Bodies;

/// <summary>
///     Gives the engine's routines a longer header with other code in it. A reader that knows only one header length
///     starts reading inside the header.
/// </summary>
internal sealed class LongHeaders : ImageTrick
{
    /// <summary>The stack a body with a short header may use.</summary>
    private const ushort TinyStack = 8;

    public override string Name => "long-headers";

    public override ParserTrickLayer Layer => ParserTrickLayer.Bodies;

    public override void Prepare(ModuleEditor module)
    {
        module.Note([
            .. module.FindOwners().SelectMany(type => type.Methods).Where(method => method.CilMethodBody is not null)
        ]);
    }

    public override void Apply(ImageEditor image)
    {
        var methods = image.Rows<MethodDefinitionRow>();
        List<LongHeaderBody> changed = [];
        foreach (var (row, body, _) in image.ReadBodies())
        {
            if (!image.Noted.Contains(row)) continue;

            ref var method = ref methods.GetRowRef(row);
            var longer = new LongHeaderBody(body, TinyStack, WriteDecoy(image, method.Signature));
            method.Body = longer.ToReference();
            changed.Add(longer);
        }

        var offered = changed.ToArray();
        image.Random.Shuffle(offered);
        foreach (var body in offered) image.OfferBytes(facts => facts.Before(body.Rva, body.GetHeader()));
    }

    // The code must have no tokens because nothing gives it new ones.
    private static byte[] WriteDecoy(ImageEditor image, uint signature)
    {
        var number = new byte[sizeof(long)];
        image.Random.NextBytes(number);

        return ReturnOf(image.ReadBlob(signature)) switch
        {
            ElementType.Void => [(byte)CilCode.Ret],
            ElementType.I8 or ElementType.U8 => [(byte)CilCode.Ldc_I8, .. number, (byte)CilCode.Ret],
            ElementType.R8 => [(byte)CilCode.Ldc_R8, .. number, (byte)CilCode.Ret],
            ElementType.Boolean or ElementType.I1 or ElementType.U1 or ElementType.I2 or ElementType.U2
                or ElementType.Char or ElementType.I4 or ElementType.U4 =>
                [(byte)CilCode.Ldc_I4, .. number[..sizeof(int)], (byte)CilCode.Ret],
            ElementType.I or ElementType.U or ElementType.Ptr or ElementType.FnPtr =>
                [(byte)CilCode.Ldc_I4, .. number[..sizeof(int)], (byte)CilCode.Conv_U, (byte)CilCode.Ret],
            _ => [(byte)CilCode.Ldnull, (byte)CilCode.Ret]
        };
    }

    private static ElementType ReturnOf(ReadOnlySpan<byte> signature)
    {
        const byte generic = 0x10;
        var at = 1;
        if ((signature[0] & generic) != 0) ImageEditor.Decompress(signature, ref at);

        ImageEditor.Decompress(signature, ref at);
        while ((ElementType)signature[at] is ElementType.CModOpt or ElementType.CModReqD)
        {
            at++;
            ImageEditor.Decompress(signature, ref at);
        }

        return (ElementType)signature[at];
    }
}
