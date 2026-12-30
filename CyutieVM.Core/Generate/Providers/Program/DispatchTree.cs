using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Generate.Providers.Program;

/// <summary>Writes a comparison tree that sends a value to the destination of the number it equals.</summary>
internal sealed class DispatchTree
{
    /// <summary>The maximum number of values one leaf of the tree tests for equality.</summary>
    public const int WidestLeaf = 3;

    private readonly WordStream _words;

    public DispatchTree(WordStream words)
    {
        _words = words;
    }

    /// <summary>Writes the tree over every arm and the destination for a value that matches none.</summary>
    public void Write(
        IEngineTarget target,
        MeaningValue word,
        IReadOnlyList<(long Number, EngineLabel Lands)> arms,
        EngineLabel otherwise,
        PathedArms? paths = null)
    {
        if (arms.Count == 0)
            throw new EmissionException("A dispatch sends a value to the arm that names it but this one has no arm.");

        var decoding = new PositionDecoding(_words, target.Keys);
        List<(long Number, EngineLabel Lands)> ordered =
        [
            .. arms
                .Select(arm => (Number: decoding.Of(arm.Number), arm.Lands))
                .OrderBy(arm => unchecked((ulong)arm.Number))
        ];

        for (var at = 1; at < ordered.Count; at++)
            if (ordered[at].Number == ordered[at - 1].Number)
                throw new EmissionException(
                    $"Two arms of this dispatch have the number {ordered[at].Number}. The second can never be "
                    + "reached.");

        Dictionary<long, IReadOnlyList<long>> accepted = [];
        if (paths is not null)
            foreach (var arm in arms)
                if (paths.Accepted.TryGetValue(arm.Number, out var cells))
                    accepted[decoding.Of(arm.Number)] = cells;

        Split(
            target,
            decoding.Write(target, word),
            ordered,
            otherwise,
            accepted.Count == 0 ? null : paths?.Cell,
            accepted);
    }

    private void Split(
        IEngineTarget target,
        MeaningValue word,
        List<(long Number, EngineLabel Lands)> arms,
        EngineLabel otherwise,
        MeaningValue? cell,
        Dictionary<long, IReadOnlyList<long>> accepted)
    {
        var leaf = 1 + (int)(_words.Next() % WidestLeaf);
        if (arms.Count <= leaf)
        {
            Tested(target, word, arms, otherwise, cell, accepted);

            return;
        }

        var quarter = Math.Max(1, arms.Count / 4);
        var pivot = quarter + (int)(_words.Next() % (ulong)(arms.Count - (2 * quarter) + 1));
        var below = arms[..pivot];
        var above = arms[pivot..];
        var lower = target.Compare(
            MeaningRelation.Less, word, target.Constant(word.Type, above[0].Number));

        var later = target.Label();
        if (_words.Next() % 2 == 0)
        {
            target.GoToWhen(lower, false, later);
            Split(target, word, below, otherwise, cell, accepted);
            target.Mark(later);
            Split(target, word, above, otherwise, cell, accepted);

            return;
        }

        target.GoToWhen(lower, true, later);
        Split(target, word, above, otherwise, cell, accepted);
        target.Mark(later);
        Split(target, word, below, otherwise, cell, accepted);
    }

    private void Tested(
        IEngineTarget target,
        MeaningValue word,
        List<(long Number, EngineLabel Lands)> arms,
        EngineLabel otherwise,
        MeaningValue? cell,
        Dictionary<long, IReadOnlyList<long>> accepted)
    {
        List<(long Number, EngineLabel Lands)> left = [.. arms];
        while (left.Count > 0)
        {
            var taken = (int)(_words.Next() % (ulong)left.Count);
            var (number, lands) = left[taken];
            left.RemoveAt(taken);

            if (cell is not null && accepted.TryGetValue(number, out var cells))
            {
                var mixed = target.Compute(MeaningEffect.Xor, word.Type, [word, cell]);
                foreach (var held in cells)
                    target.GoToWhen(
                        target.Compare(MeaningRelation.Equal, mixed, target.Constant(word.Type, number ^ held)),
                        true,
                        lands);

                continue;
            }

            target.GoToWhen(
                target.Compare(MeaningRelation.Equal, word, target.Constant(word.Type, number)), true, lands);
        }

        target.GoTo(otherwise);
    }
}
