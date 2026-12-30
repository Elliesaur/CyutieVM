using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Emit.Keys;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Providers.Program;

internal static class PathChecks
{
    private const string Routine = "pathedDispatch";

    private const ulong Checking = 0x50_41_54_48_43_48_4B_53UL;

    private const int Arms = 6;

    private static readonly MeaningType Word = PlacedBlocks.Word;

    /// <summary>Checks a dispatch of plain and path dependent arms against the cell of each predecessor.</summary>
    public static void Run(KeyWords keys, ulong seed)
    {
        var words = new WordStream(seed, Checking);
        var level = new MeaningTarget(current: keys);
        var routine = level.DeclareRoutine(Routine, Word, [Word, Word]);
        var (value, path) = level.Begin(routine);

        var numbers = new long[Arms];
        var cells = new List<long>[Arms];
        List<(long Number, EngineLabel Lands)> arms = [];
        Dictionary<long, IReadOnlyList<long>> accepted = [];
        for (var arm = 0; arm < Arms; arm++)
        {
            numbers[arm] = unchecked((long)words.Next());
            cells[arm] = [];
            arms.Add((numbers[arm], level.Label()));
            if (arm % 2 == 0) continue;

            for (var pred = 0; pred <= arm % BlockPaths.MostPredecessors; pred++) cells[arm].Add(unchecked((long)words.Next()));

            accepted[numbers[arm]] = cells[arm];
        }

        var otherwise = level.Label();
        new DispatchTree(new WordStream(seed, Checking ^ 1UL)).Write(
            level, value, arms, otherwise, new PathedArms(path, accepted));

        level.Mark(otherwise);
        PlacedBlocks.Refuse(level);
        for (var arm = 0; arm < Arms; arm++)
        {
            level.Mark(arms[arm].Lands);
            level.Return(level.Constant(Word, arm + 1));
        }

        level.End();

        var program = EmittedRoutines.Wrote(level, Requirement.Program, "path decode", Routine);
        var follows = new Dictionary<int, MeaningProgram>();
        var strangers = new List<long> { 0, 1, long.MaxValue };
        foreach (var held in cells)
            strangers.AddRange(held);

        for (var arm = 0; arm < Arms; arm++)
        {
            if (cells[arm].Count == 0)
            {
                foreach (var stranger in strangers)
                    Expect(program, follows, numbers[arm], stranger, arm + 1);

                continue;
            }

            foreach (var cell in cells[arm])
                Expect(program, follows, numbers[arm], cell, arm + 1);

            foreach (var stranger in strangers.Concat(cells[arm].Select(cell => cell ^ 1)))
            {
                if (cells[arm].Contains(stranger)) continue;

                if (DispatchFollower.Refuses(
                        program, [unchecked((ulong)numbers[arm]), unchecked((ulong)stranger)], follows))
                    continue;

                throw new SelfCheckException(
                    $"A path dependent block numbered {numbers[arm]} is reached under the cell {stranger} that no "
                    + "predecessor of it writes.");
            }
        }
    }

    private static void Expect(
        MeaningProgram program, IReadOnlyDictionary<int, MeaningProgram> follows, long number, long cell, int result)
    {
        var read = DispatchFollower.GetResult(program, [unchecked((ulong)number), unchecked((ulong)cell)], follows);
        if (read == (ulong)result) return;

        throw new SelfCheckException(
            $"A block numbered {number} is reached under the cell {cell} and is {result} but the dispatch returns "
            + $"{read} for it.");
    }
}
