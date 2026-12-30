using System.Buffers.Binary;
using CyutieVM.Core.EGraph;
using CyutieVM.Core.Values;

namespace CyutieVM.Core.Protection.Encoding;

/// <summary>A bijection over 64-bit values chosen from a site key.</summary>
internal sealed class EqualityMixer
{
    public const int KeyLength = 32;

    private const int AddStep = 0;

    private const int RightStep = 1;

    private const int LeftStep = 2;

    private const int MaxShift = 63;

    private static readonly int[][] Orders =
    [
        [AddStep, RightStep, LeftStep],
        [AddStep, LeftStep, RightStep],
        [RightStep, AddStep, LeftStep],
        [RightStep, LeftStep, AddStep],
        [LeftStep, AddStep, RightStep],
        [LeftStep, RightStep, AddStep]
    ];

    private readonly ulong _addend;
    private readonly int _leftShift;
    private readonly int[] _order;
    private readonly int _rightShift;

    public EqualityMixer(ReadOnlySpan<byte> siteKey)
    {
        if (siteKey.Length < KeyLength)
            throw new ArgumentException(
                $"A mixer draw needs {KeyLength} key bytes but was given {siteKey.Length}.",
                nameof(siteKey));

        _addend = BinaryPrimitives.ReadUInt64LittleEndian(siteKey);
        _rightShift = 1 + (int)(BinaryPrimitives.ReadUInt64LittleEndian(siteKey[8..]) % MaxShift);
        _leftShift = 1 + (int)(BinaryPrimitives.ReadUInt64LittleEndian(siteKey[16..]) % MaxShift);
        _order = Orders[(int)(BinaryPrimitives.ReadUInt64LittleEndian(siteKey[24..]) % (ulong)Orders.Length)];
    }

    public ulong Apply(ulong value)
    {
        var result = value;
        foreach (var step in _order)
            result = Step(step, result);

        return result;
    }

    public EClassId Build(EGraph.EGraph graph, EClassId value)
    {
        var result = value;
        foreach (var step in _order)
            result = BuildStep(graph, step, result);

        return result;
    }

    private ulong Step(int step, ulong value)
    {
        return step switch
        {
            AddStep => unchecked(value + _addend),
            RightStep => value ^ (value >> _rightShift),
            _ => value ^ (value << _leftShift)
        };
    }

    private EClassId BuildStep(EGraph.EGraph graph, int step, EClassId value)
    {
        if (step == AddStep)
            return graph.Add(new ENode(ENodeOp.Add,
                [value, graph.AddConst(Value.I64(unchecked((long)_addend)))]));

        var op = step == RightStep ? ENodeOp.Shr : ENodeOp.Shl;
        var distance = graph.AddConst(Value.I64(step == RightStep ? _rightShift : _leftShift));
        var shifted = graph.Add(new ENode(op, [value, distance]));
        return graph.Add(new ENode(ENodeOp.Xor, [value, shifted]));
    }
}
