using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Generate.Providers.Program;

/// <summary>Distributes the blocks of a program among routines and writes them.</summary>
internal static class BlockRoutines
{
    private const ulong Dealing = 0x44_45_41_4C_42_4C_4B_53UL;

    private const ulong Dispatching = 0x42_52_54_4E_44_49_53_50UL;

    private static readonly MeaningType Word = PlacedBlocks.Word;

    /// <summary>Divides the blocks of a program among routines of at most a given number of blocks.</summary>
    public static IReadOnlyList<IReadOnlyList<int>> Deal(
        MeaningProgram program, IReadOnlyList<int> starts, VariantAssignment variant, int bound, string form)
    {
        var words = new WordStream(
            PlacedBlocks.HeadsOf(variant, variant.SlotOf(starts[0])), Dealing ^ unchecked((ulong)program.Id));
        var order = PlacedBlocks.BlockOrder(starts.Count, words);

        List<IReadOnlyList<int>> groups = [];
        foreach (var (first, past) in PositionRuns.Runs(program, starts, variant, bound, form, order))
            groups.Add([.. order.Skip(first).Take(past - first)]);

        return groups;
    }

    /// <summary>Writes a routine for each group and registers it for the positions of its blocks.</summary>
    public static IReadOnlyList<ApiMethod> Write(
        string name,
        MeaningProgram program,
        IReadOnlyList<int> starts,
        IReadOnlyList<IReadOnlyList<int>> groups,
        IReadOnlyList<long> numbers,
        IReadOnlyList<long> results,
        VariantAssignment variant,
        IEngineTarget target,
        IOperationSink stands,
        bool isFoundByNumber = false)
    {
        List<ApiMethod> routines = [];
        for (var group = 0; group < groups.Count; group++)
            routines.Add(target.DeclareRoutine($"{name}{program.Id}_{group}", Word, [Word]));

        for (var group = 0; group < groups.Count; group++)
        {
            var held = groups[group];
            var position = target.Begin(routines[group])[0];
            var words = new WordStream(
                PlacedBlocks.HeadsOf(variant, variant.SlotOf(starts[held[0]])),
                Dispatching ^ unchecked((ulong)program.Id) ^ ((ulong)group << 32));

            List<(long Number, EngineLabel Lands)> arms = [];
            foreach (var block in held) arms.Add((numbers[block], target.Label()));

            var pathed = stands.ReadPath(target, held.Select(block => (numbers[block], starts[block])));

            // Whoever found a routine by its number has compared it already.
            if (!isFoundByNumber || held.Count > 1 || pathed is not null)
            {
                var otherwise = target.Label();
                new DispatchTree(words).Write(target, position, arms, otherwise, pathed);

                target.Mark(otherwise);
                PlacedBlocks.Refuse(target);
            }

            foreach (var arm in PlacedBlocks.BlockOrder(arms.Count, words))
            {
                var block = held[arm];
                target.Mark(arms[arm].Lands);
                if (starts[block] == 0) stands.ReadInputs();

                var past = block + 1 < starts.Count ? starts[block + 1] : program.Operations.Count;
                for (var at = starts[block]; at < past; at++) stands.Write(at);

                target.Return(target.Constant(Word, results[block]));
            }

            target.End();
            stands.RegisterPositionRoutine([.. held.Select(block => numbers[block])], routines[group]);
        }

        return routines;
    }

    internal static void WriteRecovers(
        IReadOnlyList<ApiMethod> family,
        long position,
        MeaningOp operation,
        VariantAssignment variant,
        int operationIndex,
        IEngineTarget target,
        FormParameters parameters)
    {
    }

    internal static long PositionOf(
        ProgramLayout laid,
        MeaningProgram program,
        int operation,
        VariantAssignment variant,
        FormParameters parameters, string form)
    {
        return PlacedBlocks.PositionOf(program, operation, variant, parameters, form);
    }
}
