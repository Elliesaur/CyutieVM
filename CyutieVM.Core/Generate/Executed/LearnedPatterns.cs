using CyutieVM.Core.Crypto.Primitives;

namespace CyutieVM.Core.Generate.Executed;

/// <summary>The patterns learned from the executed programs of a build.</summary>
internal sealed class LearnedPatterns
{
    private const int Occurrences = 2;
    private const int Dispatch = 2;

    private readonly List<(string Left, string Right)> _merges = [];
    private readonly int _longest;

    private LearnedPatterns(int longest)
    {
        _longest = longest;
    }

    public static LearnedPatterns None { get; } = new(1);

    /// <summary>Gets the operation count of each pattern in learning order.</summary>
    public IReadOnlyList<int> Lengths { get; private set; } = [];

    /// <summary>Gets the number of operations covered by the patterns.</summary>
    public int Covered { get; private set; }

    public static LearnedPatterns Learn(IReadOnlyList<PatternSequence> sequences, int most, int longest, ulong tie)
    {
        var learned = new LearnedPatterns(longest);
        var tokens = sequences.Select(sequence => learned.Tokenize(sequence)).ToList();
        while (learned._merges.Count < most)
        {
            Dictionary<(string, string), (int Count, long Weight)> met = [];
            for (var at = 0; at < sequences.Count; at++)
            {
                var run = tokens[at];
                var lastSelf = -2;
                for (var token = 0; token + 1 < run.Count; token++)
                {
                    if (!learned.Joins(sequences[at], run[token], run[token + 1])) continue;

                    if (run[token].Key == run[token + 1].Key)
                    {
                        if (lastSelf == token - 1) continue;

                        lastSelf = token;
                    }

                    var pair = (run[token].Key, run[token + 1].Key);
                    var (count, weight) = met.GetValueOrDefault(pair);
                    met[pair] = (count + 1, weight + (sequences[at].Weights[run[token].Start] * Saved(sequences[at], run[token], run[token + 1])));
                }
            }

            var best = met.Where(pair => pair.Value.Count >= Occurrences)
                .OrderByDescending(pair => pair.Value.Weight)
                .ThenByDescending(pair => pair.Value.Count)
                .ThenBy(pair => Hashed(pair.Key.Item1, pair.Key.Item2, tie))
                .ThenBy(pair => pair.Key.Item1, StringComparer.Ordinal)
                .ThenBy(pair => pair.Key.Item2, StringComparer.Ordinal)
                .Select(pair => pair.Key)
                .FirstOrDefault();

            if (best.Item1 is null) break;

            learned._merges.Add(best);
            for (var at = 0; at < sequences.Count; at++)
                tokens[at] = learned.Merged(sequences[at], tokens[at], best);
        }

        List<int> lengths = [];
        foreach (var (left, right) in learned._merges) lengths.Add(Steps(left) + Steps(right));

        learned.Lengths = lengths;
        learned.Covered = tokens.Sum(run => run.Where(token => token.Count > 1).Sum(token => token.Count));

        return learned;
    }

    private static int Saved(PatternSequence sequence, Token first, Token second)
    {
        return Dispatch
               + sequence.PassCost(first.Start, first.Count + second.Count)
               - sequence.PassCost(first.Start, first.Count)
               - sequence.PassCost(second.Start, second.Count);
    }

    /// <summary>Returns the start and operation count of each token of a program.</summary>
    public IReadOnlyList<(int Start, int Count)> Runs(PatternSequence sequence)
    {
        return [.. Tokenize(sequence).Select(token => (token.Start, token.Count))];
    }

    private static int Steps(string key)
    {
        return key.Count(character => character == '&') + 1;
    }

    private static ulong Hashed(string left, string right, ulong tie)
    {
        return SeededRandom.Hash(tie, left + "\n" + right);
    }

    private List<Token> Tokenize(PatternSequence sequence)
    {
        var tokens = new List<Token>(sequence.Keys.Count);
        for (var at = 0; at < sequence.Keys.Count; at++) tokens.Add(new Token(sequence.Keys[at], at, 1));

        foreach (var merge in _merges) tokens = Merged(sequence, tokens, merge);

        return tokens;
    }

    private List<Token> Merged(PatternSequence sequence, List<Token> tokens, (string Left, string Right) merge)
    {
        var merged = new List<Token>(tokens.Count);
        for (var at = 0; at < tokens.Count; at++)
        {
            var token = tokens[at];
            if (at + 1 < tokens.Count
                && token.Key == merge.Left
                && tokens[at + 1].Key == merge.Right
                && Joins(sequence, token, tokens[at + 1]))
            {
                merged.Add(new Token(merge.Left + "&" + merge.Right, token.Start, token.Count + tokens[at + 1].Count));
                at++;
            }
            else
            {
                merged.Add(token);
            }
        }

        return merged;
    }

    private bool Joins(PatternSequence sequence, Token first, Token second)
    {
        return first.Count + second.Count <= _longest && sequence.Joins[first.Start + first.Count - 1];
    }

    private readonly record struct Token(string Key, int Start, int Count);
}
