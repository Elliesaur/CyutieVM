using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;

namespace CyutieVM.Core.Compile;

/// <summary>Binds the key material of a run to a process that has no instrumentation.</summary>
internal sealed class BoundKeyBytes
{
    private const int Places = 8;

    private const int Bits = 8;

    private readonly ulong _first;
    private readonly ulong _second;
    private readonly ulong _third;
    private readonly int _shape;

    private BoundKeyBytes(
        long mask, MethodDefinition recovers, ulong first, ulong second, ulong third, int shape)
    {
        Mask = mask;
        Recovers = recovers;
        _first = first;
        _second = second;
        _third = third;
        _shape = shape;
    }

    public long Mask { get; }

    public MethodDefinition Recovers { get; }

    public static BoundKeyBytes? Choose(KeySchedule keys, MethodDefinition? recovers)
    {
        if (recovers is null) return null;

        var mask = Word(keys);
        var (first, second, third, shape) = WholeProgramCompiler.InstrumentationParts(keys, mask);

        return new BoundKeyBytes(mask, recovers, first, second, third, shape);
    }

    public byte[] Masking(IReadOnlyList<byte> material)
    {
        var word = unchecked((ulong)Mask);
        var stored = new byte[material.Count];
        for (var at = 0; at < stored.Length; at++)
            stored[at] = (byte)(material[at] ^ (byte)(word >> ((at % Places) * Bits)));

        return stored;
    }

    /// <summary>Writes the mask as arithmetic over chosen immediates.</summary>
    public void WriteMask(CilInstructionCollection il)
    {
        il.Add(CilOpCodes.Ldc_I8, unchecked((long)_first));
        il.Add(CilOpCodes.Ldc_I8, unchecked((long)_second));
        il.Add(WholeProgramCompiler.Joins(_shape));
        il.Add(CilOpCodes.Ldc_I8, unchecked((long)_third));
        il.Add(WholeProgramCompiler.Closes(_shape));
    }

    private static long Word(KeySchedule keys)
    {
        var chosen = keys.Subkey("instrumentation/v1", Places);
        var word = 0UL;
        for (var at = 0; at < Places; at++) word |= (ulong)chosen[at] << (at * Bits);

        return unchecked((long)word);
    }
}
