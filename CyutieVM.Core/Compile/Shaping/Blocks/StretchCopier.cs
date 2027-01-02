using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Cil;

namespace CyutieVM.Core.Compile.Shaping.Blocks;

/// <summary>
///     Copies stretches of a body with the loops inside them. A run goes through one copy each time it gets there.
/// </summary>
internal sealed class StretchCopier
{
    private const int Shortest = 8;

    private const int Longest = 90;

    /// <summary>A method has one stretch for this many instructions.</summary>
    private const int Spacing = 60;

    private readonly CilMethodBody _body;
    private readonly CodeCopier _copier;
    private readonly HashSet<CilInstruction> _copied = new(ReferenceEqualityComparer.Instance);

    public StretchCopier(MethodDefinition method)
    {
        _body = method.CilMethodBody ?? throw new ArgumentException($"{method} has no body.", nameof(method));
        _copier = new CodeCopier(_body);
    }

    /// <summary>Copies stretches and returns the number of instructions added.</summary>
    public int Copy(int room, Random draw, PathChooser paths, bool isRepeated)
    {
        var code = _body.Instructions;
        code.ExpandMacros();
        var before = code.Count;
        for (var left = 1 + before / Spacing; left > 0; left--)
        {
            if (FindStretch(room - (code.Count - before), draw) is not var (first, last)) break;

            var copies = isRepeated ? PathChooser.SeldomCopies : 2 + draw.Next(2);
            if ((last - first + 1) * (copies - 1) > room - (code.Count - before)) copies = 2;

            var written = _copier.Write(first, last, copies);
            foreach (var copy in written) _copied.UnionWith(copy);

            _copier.Choose(written, isRepeated ? paths.PickSeldom() : paths.PickEachTime(copies));
        }

        code.OptimizeMacros();

        return code.Count - before;
    }

    private (int First, int Last)? FindStretch(int room, Random draw)
    {
        var code = _body.Instructions;
        var heights = StackHeights.Of(_body);
        if (heights.Conflicted) return null;

        var loops = CilFlow.Loops(code);
        var starts = Enumerable.Range(0, code.Count)
            .Where(at => heights.At(at) == 0 && (at == 0 || !CilFlow.IsPrefix(code[at - 1])))
            .ToArray();
        var firsts = starts.ToArray();
        draw.Shuffle(firsts);
        foreach (var first in firsts)
        {
            var ends = starts.Where(end => end - first is >= Shortest and <= Longest && end - first <= room).ToArray();
            draw.Shuffle(ends);
            foreach (var end in ends)
                if (IsFree(first, end) && _copier.FindEntry(first, end - 1) == first
                    && _copier.CanPrecede(first, end - 1))
                    return (first, end - 1);
        }

        return null;

        // A pick inside a loop would cost time in every turn.
        bool IsFree(int from, int to)
        {
            var (start, end) = (code[from].Offset, code[to - 1].Offset);

            return !loops.Any(loop => loop.From <= end && loop.To >= start && (loop.From < start || loop.To > end))
                   && !code.Skip(from).Take(to - from).Any(_copied.Contains);
        }
    }
}
