using System.Buffers.Binary;
using CyutieVM.Core.EGraph;
using CyutieVM.Core.Select.Sets;
using CyutieVM.Core.Values;

namespace CyutieVM.Core.Protection.Encoding;

/// <summary>Encodes a literal as <c>~(x + k)</c> with an addend chosen from the site key.</summary>
internal sealed class ComplementAddEncoding : IEncoding
{
    public string Name => "complement-add";

    public Value Encode(Value plain, ReadOnlySpan<byte> key)
    {
        return Value.I64(unchecked(~(plain.AsI64() + (long)Addend(key))));
    }

    public Term Decode(ReadOnlySpan<byte> key)
    {
        return Term.Of(ENodeOp.Add,
            Term.Of(ENodeOp.Not, Term.Reads(true)),
            Term.Literal(unchecked((ulong)-(long)Addend(key))));
    }

    private static ulong Addend(ReadOnlySpan<byte> key)
    {
        if (key.Length < 8)
            throw new ArgumentException("A complement-add encoding needs at least eight key bytes.", nameof(key));

        return BinaryPrimitives.ReadUInt64LittleEndian(key);
    }
}
