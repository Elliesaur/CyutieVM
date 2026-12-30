using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using CyutieVM.Core.EGraph;
using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Providers.Program;

internal static class PlacedBlocks
{
    public const string Blocks = "blocks";

    public const string BlockOrigin = "block-origin";

    /// <summary>The value a block returns when the activation ended in it. No block has it.</summary>
    public const string NoBlock = "unheld-block";

    /// <summary>The value chosen for each slot to shift the numbering of its band.</summary>
    public const string Heads = "heads";

    public const string SpreadFirst = "spread-first";

    public const string SpreadSecond = "spread-second";

    public const string SpreadBias = "spread-bias";

    private const ulong PositionSpace = 0xFFFF_FFFFUL;

    private const ulong AboveEveryPlace = 0x8000_0000UL;

    private const int PositionFold = 16;

    private const long LeastBlocks = 8;

    private const long BlockSpan = 16;

    private const long LeastOrigin = 1;

    private const long OriginSpan = 15;

    private const ulong Chaining = 0x43_48_41_49_4E_4F_4E_45UL;

    // Cached because every block of every program asks for the numbering of its band.
    private static readonly ConditionalWeakTable<FormParameters, ConcurrentDictionary<(int Slot, ulong Heads), long[]>>
        Numberings = new();

    public static MeaningType Word => WordMasks.Word;

    /// <summary>Gets the cost of each operation when the host runs the block itself.</summary>
    public static IReadOnlyDictionary<ENodeOp, int> Prices { get; } = new Dictionary<ENodeOp, int>
    {
        [ENodeOp.Param] = 0,
        [ENodeOp.BlockInput] = 0,
        [ENodeOp.Effect] = 0,
        [ENodeOp.Region] = 0,
        [ENodeOp.Return] = 0,
        [ENodeOp.Const] = 1,
        [ENodeOp.Add] = 1,
        [ENodeOp.And] = 1,
        [ENodeOp.Not] = 1,
        [ENodeOp.Shl] = 1,
        [ENodeOp.Shr] = 1,
        [ENodeOp.Sub] = 1,
        [ENodeOp.Or] = 1,
        [ENodeOp.Xor] = 1,
        [ENodeOp.Truncate] = 1,
        [ENodeOp.Cmp] = 1,

        // A value arriving from two blocks is written by each of them. A merge costs two writes and no instruction of
        // its own.
        [ENodeOp.SelectOnCompare] = 2,
        [ENodeOp.Select] = 3,
        [ENodeOp.Mul] = 1,
        [ENodeOp.Div] = 1,
        [ENodeOp.Rem] = 1,
        [ENodeOp.DivUn] = 1,
        [ENodeOp.RemUn] = 1,

        [ENodeOp.AddOvf] = 2,
        [ENodeOp.SubOvf] = 2,
        [ENodeOp.MulOvf] = 2,
        [ENodeOp.NullCheck] = 2,
        [ENodeOp.RaiseIf] = 2,
        [ENodeOp.ExceptionObject] = 1,
        [ENodeOp.ExceptionKey] = 1,
        [ENodeOp.FaultingValue] = 1,

        [ENodeOp.Call] = 1,
        [ENodeOp.MethodAddr] = 1,
        [ENodeOp.CallVirt] = 1,
        [ENodeOp.Syscall] = 3,
        [ENodeOp.CastCheck] = 3,
        [ENodeOp.BoundsCheck] = 3,
        [ENodeOp.FrameAddr] = 1,
        [ENodeOp.Stored] = 1
    };

    public static FormParameters Chosen(FormParameters parameters, WordStream words, long needed)
    {
        var blocks = Math.Max(LeastBlocks, needed) + (long)(words.Next() % BlockSpan);
        var origin = LeastOrigin + (long)(words.Next() % OriginSpan);
        var unheld = (long)(words.Next() % (ulong)origin);
        var first = (words.Next() | 1UL) & PositionSpace;
        var second = (words.Next() | 1UL) & PositionSpace;
        var zeroed = (words.Next() & PositionSpace) | AboveEveryPlace;
        var bias = unchecked(0UL - Mixed(zeroed, first, second)) & PositionSpace;

        return parameters
            .WithNumber(Blocks, blocks)
            .WithNumber(BlockOrigin, origin)
            .WithNumber(NoBlock, unheld)
            .WithNumber(SpreadFirst, (long)first)
            .WithNumber(SpreadSecond, (long)second)
            .WithNumber(SpreadBias, (long)bias);
    }

    /// <summary>
    ///     Copies the placed blocks of one form into another's parameters to make both number programs alike.
    /// </summary>
    public static FormParameters Shared(FormParameters from, FormParameters into)
    {
        string[] placed = [Blocks, BlockOrigin, NoBlock, SpreadFirst, SpreadSecond, SpreadBias];
        var shared = FormParameters.None;
        foreach (var (name, value) in into.Numbers)
            shared = shared.WithNumber(name, placed.Contains(name) ? from.Number(name) : value);
        foreach (var name in placed.Where(name => !into.Numbers.ContainsKey(name)))
            shared = shared.WithNumber(name, from.Number(name));
        foreach (var (name, value) in into.Choices) shared = shared.WithChoice(name, value);
        foreach (var capability in into.Capabilities) shared = shared.Publishing(capability);

        return shared;
    }

    public static long NameOf(int program, string form)
    {
        if (program >= 0) return program;

        throw new EmissionException(
            $"The Program form '{form}' names a program by its position in the program list but {program} is not one.");
    }

    /// <summary>Returns the value that no block has. It ends a walk over a program.</summary>
    public static long Ended(FormParameters parameters)
    {
        return Spread(parameters, parameters.Number(NoBlock));
    }

    /// <summary>Maps a place of a band to its position by a bijection of the 32-bit position space.</summary>
    public static long Spread(FormParameters parameters, long place)
    {
        var word = Mixed(
            unchecked((ulong)place), (ulong)parameters.Number(SpreadFirst), (ulong)parameters.Number(SpreadSecond));

        return (long)((word + (ulong)parameters.Number(SpreadBias)) & PositionSpace);
    }

    private static ulong Mixed(ulong place, ulong first, ulong second)
    {
        var word = unchecked(place * first) & PositionSpace;
        word ^= word >> PositionFold;

        return unchecked(word * second) & PositionSpace;
    }

    public static void Refuse(IEngineTarget target)
    {
        EngineRefusal.Raise(target, EngineRefusal.NoProgramRoutine);
    }

    public static long PositionOf(
        MeaningProgram program, int operation, VariantAssignment variant, FormParameters parameters, string form)
    {
        if (operation < 0 || operation >= program.Operations.Count)
            throw new EmissionException(
                $"The Program form '{form}' counts blocks but {operation} is not one of the {program.Operations.Count} "
                + "operations this program has.");

        // The form has already checked the program by cutting it.
        var starts = program.Blocks();
        var block = 0;
        while (block + 1 < starts.Count && starts[block + 1] <= operation) block++;

        return NumberOf(starts, block, variant, parameters, form);
    }

    public static long NumberOf(
        IReadOnlyList<int> starts,
        int block,
        VariantAssignment variant,
        FormParameters parameters,
        string form)
    {
        var slot = variant.SlotOf(starts[block]);

        return Numbering(slot, parameters, HeadsOf(variant, slot), form)[block];
    }

    public static ulong HeadsOf(VariantAssignment variant, int slot)
    {
        return variant.WordFor(Requirement.Program, variant.Run.Absolute(slot), Heads);
    }

    public static IReadOnlyList<long> Numbering(int slot, FormParameters parameters, ulong heads, string form)
    {
        if (slot < 0)
            throw new EmissionException(
                $"The Program form '{form}' numbers a band a slot but {slot} is not a slot.");

        return Numberings.GetOrCreateValue(parameters)
            .GetOrAdd((slot, heads), band => Number(band.Slot, parameters, band.Heads));
    }

    private static long[] Number(int slot, FormParameters parameters, ulong heads)
    {
        var blocks = (int)parameters.Number(Blocks);
        var held = DrawOrder(blocks, heads);
        var band = parameters.Number(BlockOrigin) + (long)slot * blocks;
        var numbered = new long[blocks];
        for (var link = 0; link < blocks; link++) numbered[link] = Spread(parameters, band + held[link]);

        return numbered;
    }

    /// <summary>Returns where each block begins. Rejects a program that a band cannot number.</summary>
    public static IReadOnlyList<int> Cut(MeaningProgram program, FormParameters parameters, string form)
    {
        if (program.Operations.Count == 0)
            throw new EmissionException("This program has no operations.");

        foreach (var operation in program.Operations)
            if (!RecoveredOperations.Every.Contains(operation.Effect))
                throw new EmissionException(
                    $"The Program form '{form}' does not recover {operation.Effect}. A block containing it would run a "
                    + "different operation from the one the compiler meant.");

        var ordered = program.Blocks();
        if (ordered.Count <= parameters.Number(Blocks)) return ordered;

        throw new EmissionException(
            $"This program is cut into {ordered.Count} blocks but the Program form '{form}' numbers "
            + $"{parameters.Number(Blocks)} of them. Its band was chosen too small for this build.");
    }

    public static void WriteReaching(
        IEngineTarget target, ApiMethod reaches, FormParameters parameters, IReadOnlyList<long> numbering)
    {
        var links = (int)parameters.Number(Blocks);
        var position = target.Begin(reaches)[0];
        var held = target.Constant(Word, 0);
        var result = target.Constant(Word, 0);
        for (var link = 0; link + 1 < links; link++)
        {
            var own = WordMasks.Same(
                target, position, target.Constant(Word, numbering[link]));

            held = WordMasks.Either(target, held, own);
            result = WordMasks.Either(
                target,
                result,
                WordMasks.Both(
                    target, target.Constant(Word, numbering[link + 1]), own));
        }

        target.Return(WordMasks.Either(
            target,
            result,
            WordMasks.Both(
                target,
                target.Constant(Word, Ended(parameters)),
                WordMasks.Not(target, held))));

        target.End();
    }

    public static IReadOnlyList<int> BlockOrder(int places, WordStream words)
    {
        List<int> left = [];
        for (var place = 0; place < places; place++) left.Add(place);

        List<int> laid = [];
        while (left.Count > 0)
        {
            var taken = (int)(words.Next() % (ulong)left.Count);
            laid.Add(left[taken]);
            left.RemoveAt(taken);
        }

        return laid;
    }

    private static int[] DrawOrder(int blocks, ulong heads)
    {
        List<int> left = [];
        for (var block = 0; block < blocks; block++) left.Add(block);

        var words = new WordStream(heads, Chaining);
        var held = new int[blocks];
        for (var at = 0; at < blocks; at++)
        {
            var taken = (int)(words.Next() % (ulong)left.Count);
            held[at] = left[taken];
            left.RemoveAt(taken);
        }

        return held;
    }
}
