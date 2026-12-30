using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Generate.Providers.Program;

internal static class PositionRuns
{
    public const string ClusterBlocks = "cluster-blocks";

    public const string BlocksRoutine = "holdsBlocks";

    private const long LeastCluster = 3;

    private const long ClusterSpan = 8;

    private const ulong Clustering = 0x43_4C_55_53_54_45_52_53UL;

    private const ulong Dispatching = 0x44_49_53_50_41_54_43_48UL;

    private static readonly MeaningType Word = PlacedBlocks.Word;

    public static IReadOnlyDictionary<int, int> Unthreaded { get; } = new Dictionary<int, int>();

    public static FormParameters AddMaxBlocks(FormParameters parameters, WordStream words)
    {
        return parameters.WithNumber(ClusterBlocks, LeastCluster + (long)(words.Next() % ClusterSpan));
    }

    public static IReadOnlyList<(int First, int Past)> Runs(
        MeaningProgram program,
        IReadOnlyList<int> starts,
        VariantAssignment variant,
        int bound,
        string form,
        IReadOnlyList<int>? order = null)
    {
        if (bound < 1)
            throw new EmissionException(
                $"The Program form '{form}' has at most {bound} blocks per routine and has none.");

        var least = (bound + 1) / 2;
        var words = new WordStream(
            PlacedBlocks.HeadsOf(variant, variant.SlotOf(starts[0])), Clustering ^ unchecked((ulong)program.Id));

        List<(int First, int Past)> runs = [];
        var first = 0;
        while (first < starts.Count)
        {
            var held = least + (int)(words.Next() % (ulong)(bound - least + 1));
            var past = Math.Min(starts.Count, first + held);
            var hostCalls = 0;
            for (var at = first; at < past; at++)
            {
                var block = order?[at] ?? at;
                var end = block + 1 < starts.Count ? starts[block + 1] : program.Operations.Count;
                hostCalls += program.FaultingHostCalls(starts[block], end);
                if (hostCalls <= MeaningProgram.FaultingHostCallsPerBlock || at == first) continue;

                past = at;
                break;
            }

            runs.Add((first, past));
            first = past;
        }

        return runs;
    }

    public static int RunOf(IReadOnlyList<(int First, int Past)> runs, int block)
    {
        for (var run = 0; run < runs.Count; run++)
            if (block >= runs[run].First && block < runs[run].Past)
                return run;

        throw new EmissionException($"Block {block} is in none of the {runs.Count} runs of this program.");
    }

    public static long[] Numbers(
        IReadOnlyList<int> starts,
        VariantAssignment variant,
        FormParameters parameters,
        string form)
    {
        var numbers = new long[starts.Count];
        for (var block = 0; block < starts.Count; block++)
            numbers[block] = PlacedBlocks.NumberOf(starts, block, variant, parameters, form);

        return numbers;
    }

    public static IReadOnlyList<ApiMethod> Write(
        MeaningProgram program,
        IReadOnlyList<int> starts,
        IReadOnlyList<(int First, int Past)> runs,
        IReadOnlyList<long> numbers,
        IReadOnlyDictionary<int, int> threads,
        VariantAssignment variant,
        IEngineTarget target,
        FormParameters parameters,
        IOperationSink stands)
    {
        foreach (var (block, into) in threads)
            if (into <= block || into >= starts.Count)
                throw new EmissionException(
                    $"Block {block} is threaded into block {into} but a thread runs forward into a block of this "
                    + "program.");

        List<ApiMethod> routines = [];
        for (var run = 0; run < runs.Count; run++)
            routines.Add(target.DeclareRoutine($"{BlocksRoutine}{program.Id}_{run}", Word, [Word]));

        for (var run = 0; run < runs.Count; run++)
        {
            var position = target.Begin(routines[run])[0];
            var words = DispatchOf(variant, starts, runs[run].First, run);
            List<(long Number, EngineLabel Lands)> arms = [];
            for (var block = runs[run].First; block < runs[run].Past; block++)
                arms.Add((numbers[block], target.Label()));

            var otherwise = target.Label();
            var pathed = stands.ReadPath(
                target,
                Enumerable.Range(runs[run].First, runs[run].Past - runs[run].First)
                    .Select(block => (numbers[block], starts[block])));

            new DispatchTree(words).Write(target, position, arms, otherwise, pathed);

            target.Mark(otherwise);
            if (run + 1 < runs.Count)
                target.Return(
                    target.Call(routines[run + 1], [position])
                    ?? throw new EmissionException("A routine returns a block and the one after it returned none."));
            else
                PlacedBlocks.Refuse(target);

            foreach (var arm in PlacedBlocks.BlockOrder(arms.Count, words))
            {
                var block = runs[run].First + arm;
                target.Mark(arms[arm].Lands);
                if (starts[block] == 0) stands.ReadInputs();

                var past = block + 1 < starts.Count ? starts[block + 1] : program.Operations.Count;
                for (var at = starts[block]; at < past; at++) stands.Write(at);

                if (threads.TryGetValue(block, out var into))
                {
                    Threaded(target, routines, runs, numbers, arms, run, into);

                    continue;
                }

                target.Return(target.Constant(
                    Word,
                    RecoveredOperations.Ends(program, starts, block) ? PlacedBlocks.Ended(parameters) : numbers[block]));
            }

            target.End();
        }

        return routines;
    }

    private static void Threaded(
        IEngineTarget target,
        IReadOnlyList<ApiMethod> routines,
        IReadOnlyList<(int First, int Past)> runs,
        IReadOnlyList<long> numbers,
        IReadOnlyList<(long Number, EngineLabel Lands)> arms,
        int run,
        int into)
    {
        var holding = RunOf(runs, into);
        if (holding == run)
        {
            target.GoTo(arms[into - runs[run].First].Lands);

            return;
        }

        target.Return(
            target.Call(routines[holding], [target.Constant(Word, numbers[into])])
            ?? throw new EmissionException("A routine returns a block and the one a thread reaches returned none."));
    }

    private static WordStream DispatchOf(VariantAssignment variant, IReadOnlyList<int> starts, int first, int run)
    {
        return new WordStream(
            PlacedBlocks.HeadsOf(variant, variant.SlotOf(starts[first])), Dispatching ^ unchecked((ulong)run));
    }
}
