using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Front.Cil.Extensions;

namespace CyutieVM.Core.Front.AntiDebug;

/// <summary>Makes chosen numbers wrong for a few inputs only while a quiet reader finds something.</summary>
internal static class AntiDebugTraps
{
    /// <summary>The readers that say somebody watches. The others say that the code was changed.</summary>
    public const AntiDebugReaders Quiet =
        AntiDebugReaders.Tracer | AntiDebugReaders.Debugger | AntiDebugReaders.Executor | AntiDebugReaders.Layout
        | AntiDebugReaders.Cpu;

    /// <summary>One input in eight springs a trap that is reached once.</summary>
    private const int UsualBits = 3;

    /// <summary>One input in 64 springs a trap in code that repeats.</summary>
    private const int LoopBits = 6;

    /// <summary>The share of the traps that may be in code that repeats.</summary>
    private const int RepeatingShare = 3;

    /// <summary>The most a number is off by. A larger error would give the trap away.</summary>
    private const int MostOff = 9;

    /// <summary>Sets up to <paramref name="wanted" /> traps and returns how many there are.</summary>
    public static int Set(
        ModuleDefinition module,
        IReadOnlyList<DataLiteral> literals,
        IReadOnlySet<MethodDefinition> repeated,
        IReadOnlyList<FieldDefinition> words,
        int wanted,
        Random draw)
    {
        var shuffled = literals.Where(literal => literal.FollowsNumber).ToArray();
        draw.Shuffle(shuffled);
        var repeating = shuffled.ToLookup(
            one => repeated.Contains(one.Method) || IsInLoop(one.Method.CilMethodBody!, one.Literal));

        // A trap costs time wherever the code repeats.
        (DataLiteral Literal, int Bits)[] chosen =
        [
            .. repeating[true].Take(Math.Max(1, wanted / RepeatingShare)).Select(one => (one, LoopBits)),
            .. repeating[false].Select(one => (one, UsualBits))
        ];
        var set = Math.Min(wanted, chosen.Length);
        foreach (var (one, bits) in chosen.Take(set))
        {
            var number = new CilLocalVariable(module.CorLibTypeFactory.Int64);
            one.Method.CilMethodBody!.LocalVariables.Add(number);
            var word = module.DefaultImporter.ImportField(words[draw.Next(words.Count)]);
            Set(one.Method.CilMethodBody, one.Literal, number, word, TrapTrigger.Choose(bits, draw), draw);
        }

        return set;
    }

    private static bool IsInLoop(CilMethodBody body, CilInstruction literal)
    {
        body.Instructions.CalculateOffsets();

        return CilFlow.Loops(body.Instructions).Any(loop => loop.Contains(literal.Offset));
    }

    private static void Set(
        CilMethodBody body,
        CilInstruction literal,
        CilLocalVariable number,
        IFieldDescriptor word,
        TrapTrigger trigger,
        Random draw)
    {
        var loaded = new CilInstruction(literal.OpCode, literal.Operand);
        List<CilInstruction> trap =
        [
            new(CilOpCodes.Conv_I8),
            new(CilOpCodes.Stloc, number),
            loaded,
            // One if a quiet reader found something.
            new(CilOpCodes.Ldsfld, word),
            new(CilOpCodes.Dup),
            new(CilOpCodes.Neg),
            new(CilOpCodes.Or),
            new(CilOpCodes.Ldc_I4, 63),
            new(CilOpCodes.Shr_Un),
            .. trigger.Write(number),
            new(CilOpCodes.And),
            new(CilOpCodes.Ldc_I8, 1L + draw.Next(MostOff)),
            new(CilOpCodes.Mul)
        ];
        if (loaded.OpCode.Code != CilCode.Ldc_I8) trap.Add(new CilInstruction(CilOpCodes.Conv_I4));
        trap.Add(new CilInstruction(draw.Next(2) == 0 ? CilOpCodes.Add : CilOpCodes.Sub));

        // The first operand is copied where the literal was. A branch to the literal arrives there.
        literal.Become(CilOpCodes.Dup, null);
        body.Instructions.InsertRange(body.Instructions.IndexOf(literal) + 1, trap);
    }
}
