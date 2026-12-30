using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;

namespace CyutieVM.Core.Compile.Shaping.Engine;

/// <summary>An invertible map of an integer built from key values. It is checked before it is used.</summary>
internal sealed class ValueEncoding
{
    private const int MostInner = 2;

    private const int ProofDraws = 16;

    private static readonly ulong[] Words =
    [
        0UL, 1UL, 2UL, ulong.MaxValue, 0x8000_0000_0000_0000UL, 0x7FFF_FFFF_FFFF_FFFFUL, 0x8000_0000UL,
        0x7FFF_FFFFUL, 0xFFFF_FFFFUL, 0x1_0000_0000UL, 0xDEAD_BEEF_CAFE_F00DUL, 0x0123_4567_89AB_CDEFUL
    ];

    private readonly (Step Step, int Slot)[] _steps;
    private readonly bool _wide;

    private ValueEncoding((Step Step, int Slot)[] steps, bool wide)
    {
        _steps = steps;
        _wide = wide;
    }

    private enum Step
    {
        Add,
        Xor,
        Multiply
    }

    private ulong Mask => _wide ? ulong.MaxValue : 0xFFFF_FFFFUL;

    public static ValueEncoding Draw(bool wide, Random draw)
    {
        var steps = new (Step Step, int Slot)[1 + 1 + draw.Next(MostInner)];
        for (var at = 0; at < steps.Length - 1; at++) steps[at] = ((Step)draw.Next(3), draw.Next(2));

        steps[^1] = (Step.Multiply, 0);

        return new ValueEncoding(steps, wide);
    }

    public List<CilInstruction> Encode(EncodingKeys keys)
    {
        List<CilInstruction> code = [];
        foreach (var (step, slot) in _steps) Write(code, keys, step, slot, false);

        return code;
    }

    public List<CilInstruction> Decode(EncodingKeys keys)
    {
        List<CilInstruction> code = [];
        for (var at = _steps.Length - 1; at >= 0; at--) Write(code, keys, _steps[at].Step, _steps[at].Slot, true);

        return code;
    }

    /// <summary>Determines whether the written instructions undo each other for every value the proof covers.</summary>
    public bool Proves(EncodingKeys keys, ulong first, ulong second, Random draw)
    {
        Dictionary<CilLocalVariable, ulong> held = new(ReferenceEqualityComparer.Instance)
        {
            [keys.First] = first,
            [keys.Second] = second
        };

        Run(keys.Opening(), held, ulong.MaxValue, null);

        List<ulong> words = [.. Words];
        for (var at = 0; at < ProofDraws; at++) words.Add(unchecked((ulong)draw.NextInt64()));

        var encode = Encode(keys);
        var decode = Decode(keys);
        foreach (var word in words)
        {
            var value = word & Mask;
            var encoded = Run(encode, held, Mask, value);
            if (Run(decode, held, Mask, encoded) != value) return false;
        }

        return true;
    }

    private void Write(List<CilInstruction> code, EncodingKeys keys, Step step, int slot, bool inverse)
    {
        var word = step is Step.Multiply ? inverse ? keys.Inverse : keys.Multiplier : slot == 0 ? keys.First : keys.Second;
        code.Add(new CilInstruction(CilOpCodes.Ldloc, word));
        if (!_wide) code.Add(new CilInstruction(CilOpCodes.Conv_I4));

        code.Add(new CilInstruction(step switch
        {
            Step.Add => inverse ? CilOpCodes.Sub : CilOpCodes.Add,
            Step.Xor => CilOpCodes.Xor,
            _ => CilOpCodes.Mul
        }));
    }

    private static ulong Run(
        List<CilInstruction> code, Dictionary<CilLocalVariable, ulong> held, ulong mask, ulong? value)
    {
        Stack<ulong> stack = new();
        if (value is { } input) stack.Push(input);

        foreach (var instruction in code)
        {
            switch (instruction.OpCode.Code)
            {
                case CilCode.Ldc_I8:
                    stack.Push(unchecked((ulong)(long)instruction.Operand!) & mask);

                    break;

                case CilCode.Ldloc:
                    stack.Push(held[(CilLocalVariable)instruction.Operand!]);

                    break;

                case CilCode.Stloc:
                    held[(CilLocalVariable)instruction.Operand!] = stack.Pop();

                    break;

                case CilCode.Conv_I4:
                    stack.Push(stack.Pop() & 0xFFFF_FFFFUL);

                    break;

                default:
                    var right = stack.Pop();
                    var left = stack.Pop();
                    stack.Push(instruction.OpCode.Code switch
                    {
                        CilCode.Add => unchecked(left + right) & mask,
                        CilCode.Sub => unchecked(left - right) & mask,
                        CilCode.Mul => unchecked(left * right) & mask,
                        CilCode.Xor => left ^ right,
                        CilCode.Or => left | right,
                        _ => throw new InvalidOperationException(
                            $"No evaluation is defined for {instruction.OpCode.Code}.")
                    });

                    break;
            }
        }

        return stack.Count > 0 ? stack.Pop() : 0;
    }
}
