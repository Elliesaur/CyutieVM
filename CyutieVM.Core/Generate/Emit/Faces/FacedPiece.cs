namespace CyutieVM.Core.Generate.Emit.Faces;

/// <summary>Names the statements of a block that one place of a shared body holds.</summary>
internal sealed record FacedPiece(int Block, int First, int Past)
{
    /// <summary>The fewest statements a block is cut after.</summary>
    private const int Least = 8;

    public int Length => Past - First;

    /// <summary>
    ///     Returns the pieces that meet. The longer one of two blocks is cut and its rest meets the next block of the
    ///     other body.
    /// </summary>
    public static IReadOnlyList<(FacedPiece? Front, FacedPiece? Back)> Meet(FacedBody front, FacedBody back)
    {
        Stack<FacedPiece>[] left = [Open(front), Open(back)];
        List<(FacedPiece?, FacedPiece?)> met = [];
        while (left[0].Count + left[1].Count > 0)
        {
            var first = left[0].TryPop(out var one) ? one : null;
            var second = left[1].TryPop(out var other) ? other : null;
            if (first is not null && second is not null)
            {
                var length = Math.Max(Least, Math.Min(first.Length, second.Length));
                first = Cut(first, length, left[0]);
                second = Cut(second, length, left[1]);
            }

            met.Add((first, second));
        }

        return met;
    }

    private static Stack<FacedPiece> Open(FacedBody body)
    {
        return new Stack<FacedPiece>(
            Enumerable.Range(0, body.Blocks.Count).Where(at => !body.Blocks[at].IsProtected).Reverse()
                .Select(at => new FacedPiece(at, 0, body.Blocks[at].Statements.Count)));
    }

    // A short rest is not worth a place of its own.
    private static FacedPiece Cut(FacedPiece piece, int length, Stack<FacedPiece> left)
    {
        if (piece.Length < length + Least) return piece;

        left.Push(piece with { First = piece.First + length });

        return piece with { Past = piece.First + length };
    }
}
