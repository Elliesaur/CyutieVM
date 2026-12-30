using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Front.Cil.Extensions;

namespace CyutieVM.Core.Compile.Shaping.Blocks;

/// <summary>Writes a range of a body several times in a row. Every copy means the same.</summary>
internal sealed class CodeCopier
{
    private readonly CilMethodBody _body;

    public CodeCopier(CilMethodBody body)
    {
        _body = body ?? throw new ArgumentNullException(nameof(body));
    }

    /// <summary>
    ///     Returns the one position where control enters a range. It is null for a range with several of them and for
    ///     one that takes a part of a handler with it.
    /// </summary>
    public int? FindEntry(int first, int last)
    {
        if (CrossesHandler(first, last)) return null;

        var code = _body.Instructions;
        HashSet<int> entries = [];
        if (first == 0 || CilFlow.FallsThrough(code[first - 1])) entries.Add(first);
        for (var at = 0; at < code.Count; at++)
        {
            if (at >= first && at <= last) continue;

            foreach (var label in code[at].Labels())
                if (CilFlow.IndexOf(code, label) is var target && target >= first && target <= last)
                    entries.Add(target);
        }

        return entries.Count == 1 ? entries.Single() : null;
    }

    /// <summary>
    ///     Writes the copies and returns the instructions of each one. A branch back to the start goes on to the next
    ///     copy.
    /// </summary>
    public CilInstruction[][] Write(int first, int last, int copies)
    {
        var code = _body.Instructions;
        var original = code.Skip(first).Take(last - first + 1).ToArray();
        var labels = original.Select(instruction => instruction.Labels().ToArray()).ToArray();
        var written = new CilInstruction[copies][];
        written[0] = original;
        for (var copy = 1; copy < copies; copy++)
            written[copy] = [.. original.Select(one => new CilInstruction(one.OpCode, one.Operand))];

        CopyHandlers(first, last, written);

        // The labels are resolved before any operand changes because the first copy is the original.
        var inside = labels
            .Select(list => list.Select(label => CilFlow.IndexOf(code, label) - first).ToArray())
            .ToArray();
        for (var copy = 0; copy < copies; copy++)
        for (var at = 0; at < original.Length; at++)
        {
            if (labels[at].Length == 0) continue;

            List<ICilLabel> moved = [.. labels[at]];
            for (var which = 0; which < moved.Count; which++)
                if (inside[at][which] is var target and >= 0 && target < original.Length)
                    moved[which] = written[target == 0 ? (copy + 1) % copies : copy][target].CreateLabel();

            written[copy][at].Operand = original[at].OpCode.Code == CilCode.Switch ? moved : moved[0];
        }

        List<CilInstruction> added = [];
        for (var copy = 0; copy < copies; copy++)
        {
            if (copy > 0) added.AddRange(written[copy]);
            if (copy < copies - 1 && CilFlow.FallsThrough(original[^1]))
                added.Add(new CilInstruction(CilOpCodes.Br, code[last + 1].CreateLabel()));
        }

        code.InsertRange(last + 1, added);

        return written;
    }

    /// <summary>Determines whether code before a range would be in the same handlers as the range.</summary>
    public bool CanPrecede(int first, int last)
    {
        return !_body.ExceptionHandlers.Any(handler =>
            Ranges(handler).Any(range => range.From < first || range.To > last + 1)
            && Ranges(handler).Any(range => range.From == first || range.To == first));
    }

    /// <summary>
    ///     Has whatever enters the first copy at its start enter the one that <paramref name="pick" /> picks.
    /// </summary>
    public void Choose(CilInstruction[][] written, PathPick pick)
    {
        var code = _body.Instructions;
        var entries = written.Take(pick.Copies).Select(copy => copy[0]).ToArray();
        var picked = new CilLocalVariable(pick.Type);
        _body.LocalVariables.Add(picked);
        CilInstruction[] choice =
        [
            .. pick.Code,
            new(CilOpCodes.Stloc, picked),
            new(CilOpCodes.Ldloc, picked),
            new(CilOpCodes.Switch, entries[..^1].Select(ICilLabel (one) => one.CreateLabel()).ToList()),
            new(CilOpCodes.Br, entries[^1].CreateLabel())
        ];

        var usual = code.IndexOf(entries[0]);
        var copied = written.SelectMany(copy => copy).ToHashSet<CilInstruction>(ReferenceEqualityComparer.Instance);
        foreach (var instruction in code.Where(instruction => !copied.Contains(instruction)))
        {
            ICilLabel[] labels =
            [
                .. instruction.Labels().Select(label =>
                    CilFlow.IndexOf(code, label) == usual ? choice[0].CreateLabel() : label)
            ];
            if (labels.Length > 0)
                instruction.Operand = instruction.OpCode.Code == CilCode.Switch ? labels.ToList() : labels[0];
        }

        code.InsertRange(code.IndexOf(entries[0]), choice);
    }

    // A handler region may lie outside the range, around it or inside it.
    private bool CrossesHandler(int first, int last)
    {
        return _body.ExceptionHandlers.Any(handler => Ranges(handler)
            .Any(range => range.From <= last && first < range.To && (range.From > first || range.To <= last)
                          && (range.From < first || range.To > last)));
    }

    private IEnumerable<(int From, int To)> Ranges(CilExceptionHandler handler)
    {
        yield return (At(handler.TryStart), At(handler.TryEnd));
        if (handler.FilterStart is not null) yield return (At(handler.FilterStart), At(handler.HandlerStart));
        yield return (At(handler.HandlerStart), At(handler.HandlerEnd));

        int At(ICilLabel? label)
        {
            var at = label is null ? -1 : CilFlow.IndexOf(_body.Instructions, label);

            return at < 0 ? _body.Instructions.Count : at;
        }
    }

    private void CopyHandlers(int first, int last, CilInstruction[][] written)
    {
        foreach (var handler in _body.ExceptionHandlers.ToArray())
        {
            if (Ranges(handler).Any(range => range.From < first || range.To > last)) continue;

            for (var copy = 1; copy < written.Length; copy++)
            {
                var own = written[copy];
                _body.ExceptionHandlers.Insert(
                    _body.ExceptionHandlers.IndexOf(handler) + copy,
                    new CilExceptionHandler
                    {
                        HandlerType = handler.HandlerType,
                        TryStart = Moved(handler.TryStart),
                        TryEnd = Moved(handler.TryEnd),
                        FilterStart = Moved(handler.FilterStart),
                        HandlerStart = Moved(handler.HandlerStart),
                        HandlerEnd = Moved(handler.HandlerEnd),
                        ExceptionType = handler.ExceptionType
                    });

                ICilLabel? Moved(ICilLabel? label)
                {
                    return label is null ? null : own[CilFlow.IndexOf(_body.Instructions, label) - first].CreateLabel();
                }
            }
        }
    }
}
