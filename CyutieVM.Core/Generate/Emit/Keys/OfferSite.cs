using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Compile.Shaping.Engine;

namespace CyutieVM.Core.Generate.Emit.Keys;

/// <summary>A reading of several parser tricks. Its number is right only while all of them are there.</summary>
internal sealed class OfferSite : FactSite
{
    /// <summary>The number of offers one site takes.</summary>
    public const int AtOnce = 16;

    public OfferSite(FieldDefinition known, ReadOnlySpan<byte> drawn) : base(known, drawn)
    {
    }

    public override bool IsQuick => Kind is OfferKind.Signatures or OfferKind.Bytes;

    public required OfferKind Kind { get; init; }

    public required MethodDefinition Takes { get; init; }

    public required TypeDefinition Holder { get; init; }

    /// <summary>Gets the field the image writer fills with the tokens of the offers.</summary>
    public required FieldDefinition Tokens { get; init; }

    /// <summary>Gets the field whose data turns the hash of the offers into the number.</summary>
    public required FieldDefinition Record { get; init; }

    public ulong Correct(IEnumerable<ulong> values)
    {
        return Close(values.Aggregate(Seed, Mix));
    }

    protected override void Gather(BodyEdit edit, List<CilInstruction> il, CilLocalVariable hash)
    {
        il.Add(new CilInstruction(CilOpCodes.Ldloc, hash));
        il.Add(new CilInstruction(CilOpCodes.Ldtoken, Holder));
        il.AddRange(DataRecord.Array(Tokens));
        il.Add(new CilInstruction(CilOpCodes.Call, Takes));
        il.Add(new CilInstruction(CilOpCodes.Stloc, hash));
    }

    protected override void Correction(List<CilInstruction> il)
    {
        il.Add(new CilInstruction(CilOpCodes.Ldsfld, Record));
    }
}
