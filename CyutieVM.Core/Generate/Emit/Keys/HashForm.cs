using System.Buffers.Binary;
using System.Numerics;
using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;

namespace CyutieVM.Core.Generate.Emit.Keys;

/// <summary>
///     Represents one way of mixing a value into a hash in software and as instructions. The ways use different
///     instructions to keep any one pattern from finding them all.
/// </summary>
internal sealed class HashForm
{
    public const int DrawnBytes = 2 * sizeof(ulong) + 1;

    private const int LeastShift = 17;

    private const int Shifts = 30;

    private const int WordBits = 64;

    private static readonly CilOpCode[] Joins = [CilOpCodes.Xor, CilOpCodes.Add, CilOpCodes.Sub];

    private static readonly HashStep[][] Arrangements = [.. Arrange()];

    private readonly CilOpCode _join;
    private readonly HashStep[] _steps;
    private readonly ulong _multiplier;
    private readonly ulong _constant;
    private readonly int _shift;

    /// <summary>Initializes one of the <see cref="Count" /> forms.</summary>
    public HashForm(int index, ReadOnlySpan<byte> drawn)
    {
        _join = Joins[index % Joins.Length];
        _steps = Arrangements[index / Joins.Length];

        // An odd multiplier maps different values to different products.
        _multiplier = BinaryPrimitives.ReadUInt64LittleEndian(drawn) | 1UL;
        _constant = BinaryPrimitives.ReadUInt64LittleEndian(drawn[8..]);
        _shift = LeastShift + drawn[16] % Shifts;
    }

    public static int Count => Joins.Length * Arrangements.Length;

    public ulong Of(ulong hash, ulong value)
    {
        unchecked
        {
            hash = _join.Code switch
            {
                CilCode.Add => value + hash,
                CilCode.Sub => value - hash,
                _ => value ^ hash
            };

            foreach (var step in _steps)
                hash = step switch
                {
                    HashStep.Multiply => hash * _multiplier,
                    HashStep.FoldRight => hash ^ (hash >> _shift),
                    HashStep.FoldLeft => hash ^ (hash << _shift),
                    HashStep.Rotate => BitOperations.RotateLeft(hash, _shift),
                    HashStep.Swap => BinaryPrimitives.ReverseEndianness(hash),
                    HashStep.Add => hash + _constant,
                    HashStep.Mask => hash ^ _constant,
                    _ => ~hash
                };

            return hash;
        }
    }

    /// <summary>Writes the instructions that mix the 64 bit value on the stack into the hash.</summary>
    public void Write(List<CilInstruction> il, CilLocalVariable hash, ReferenceImporter importer)
    {
        il.Add(new CilInstruction(CilOpCodes.Ldloc, hash));
        il.Add(new CilInstruction(_join));
        foreach (var step in _steps)
            switch (step)
            {
                case HashStep.Multiply:
                    WriteConstant(il, _multiplier, CilOpCodes.Mul);
                    break;
                case HashStep.Add:
                    WriteConstant(il, _constant, CilOpCodes.Add);
                    break;
                case HashStep.Mask:
                    WriteConstant(il, _constant, CilOpCodes.Xor);
                    break;
                case HashStep.Invert:
                    il.Add(new CilInstruction(CilOpCodes.Not));
                    break;
                case HashStep.Swap:
                    il.Add(new CilInstruction(CilOpCodes.Call, importer.ImportMethod(
                        typeof(BinaryPrimitives).GetMethod(
                            nameof(BinaryPrimitives.ReverseEndianness), [typeof(ulong)])!)));
                    break;
                case HashStep.Rotate:
                    WriteShift(il, hash, CilOpCodes.Shl, _shift);
                    il.Add(new CilInstruction(CilOpCodes.Ldloc, hash));
                    il.Add(new CilInstruction(CilOpCodes.Ldc_I4, WordBits - _shift));
                    il.Add(new CilInstruction(CilOpCodes.Shr_Un));
                    il.Add(new CilInstruction(CilOpCodes.Or));
                    break;
                default:
                    WriteShift(il, hash, step is HashStep.FoldLeft ? CilOpCodes.Shl : CilOpCodes.Shr_Un, _shift);
                    il.Add(new CilInstruction(CilOpCodes.Ldloc, hash));
                    il.Add(new CilInstruction(CilOpCodes.Xor));
                    break;
            }

        il.Add(new CilInstruction(CilOpCodes.Stloc, hash));
    }

    // Every arrangement multiplies and moves bits and may have one more step anywhere among the two.
    private static IEnumerable<HashStep[]> Arrange()
    {
        foreach (var moves in new[] { HashStep.FoldRight, HashStep.FoldLeft, HashStep.Rotate, HashStep.Swap })
        foreach (var pair in new[] { new[] { HashStep.Multiply, moves }, [moves, HashStep.Multiply] })
        {
            yield return pair;

            foreach (var extra in new[] { HashStep.Add, HashStep.Mask, HashStep.Invert })
                for (var at = 0; at <= pair.Length; at++)
                    yield return [.. pair[..at], extra, .. pair[at..]];
        }
    }

    private static void WriteConstant(List<CilInstruction> il, ulong constant, CilOpCode operation)
    {
        il.Add(new CilInstruction(CilOpCodes.Ldc_I8, unchecked((long)constant)));
        il.Add(new CilInstruction(operation));
    }

    private static void WriteShift(List<CilInstruction> il, CilLocalVariable hash, CilOpCode operation, int shift)
    {
        il.Add(new CilInstruction(CilOpCodes.Stloc, hash));
        il.Add(new CilInstruction(CilOpCodes.Ldloc, hash));
        il.Add(new CilInstruction(CilOpCodes.Ldc_I4, shift));
        il.Add(new CilInstruction(operation));
    }
}
