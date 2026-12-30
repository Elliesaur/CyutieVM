using System.Buffers.Binary;
using System.Numerics;
using CyutieVM.Core.EGraph;
using CyutieVM.Core.Select.Sets;
using CyutieVM.Core.Values;

namespace CyutieVM.Core.Protection.Encoding;

/// <summary>Encodes a literal as <c>rotl(x + k, r)</c> with both constants chosen from the site key.</summary>
internal sealed class RotateAddEncoding : IEncoding
{
    public string Name => "rotate-add";

    public Value Encode(Value plain, ReadOnlySpan<byte> key)
    {
        var (rotation, addend) = Parameters(key);
        return Value.I64(unchecked((long)BitOperations.RotateLeft((ulong)plain.AsI64() + addend, rotation)));
    }

    public Term Decode(ReadOnlySpan<byte> key)
    {
        var (rotation, addend) = Parameters(key);
        var word = Term.Reads(true);

        return Term.Of(ENodeOp.Add,
            Term.Of(ENodeOp.Or,
                Term.Of(ENodeOp.Shr, word, Term.Literal((ulong)rotation)),
                Term.Of(ENodeOp.Shl, word, Term.Literal((ulong)(64 - rotation)))),
            Term.Literal(unchecked((ulong)-(long)addend)));
    }

    private static (int Rotation, ulong Addend) Parameters(ReadOnlySpan<byte> key)
    {
        if (key.Length < 16)
            throw new ArgumentException("A rotate-add encoding needs at least sixteen key bytes.", nameof(key));

        var addend = BinaryPrimitives.ReadUInt64LittleEndian(key);
        var rotation = (int)(BinaryPrimitives.ReadUInt64LittleEndian(key[8..]) % 63) + 1;
        return (rotation, addend);
    }
}
