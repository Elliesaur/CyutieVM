using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Cil;

namespace CyutieVM.Core.Generate.Emit.Analysis;

/// <summary>Reads the control flow between a body's instructions with receivers and finally blocks.</summary>
internal sealed class BodyFlow
{
    private readonly CilMethodBody _body;
    private readonly IList<CilInstruction> _code;
    private readonly Dictionary<int, int> _at = new();
    private readonly int[] _reads;
    private readonly int[] _writes;
    private readonly List<int>[] _next;

    public BodyFlow(CilMethodBody body)
    {
        _body = body;
        _code = body.Instructions;
        Words = (body.LocalVariables.Count + 63) / 64;
        _reads = new int[_code.Count];
        _writes = new int[_code.Count];
        _next = new List<int>[_code.Count];

        body.Instructions.CalculateOffsets();
        for (var at = 0; at < _code.Count; at++) _at[_code[at].Offset] = at;

        for (var at = 0; at < _code.Count; at++)
        {
            var instruction = _code[at];
            _reads[at] = instruction.IsLdloc() ? instruction.GetLocalVariableIndex() : -1;
            _writes[at] = instruction.IsStloc() ? instruction.GetLocalVariableIndex() : -1;
            _next[at] = [.. CilFlow.Positions(_code, at)];
        }

        Raised();
        Finished();
    }

    /// <summary>Gets the number of 64-bit words in a set of the body's locals.</summary>
    public int Words { get; }

    public int Count => _code.Count;

    /// <summary>Returns -1 if an instruction reads no local and otherwise the local.</summary>
    public int Reads(int at)
    {
        return _reads[at];
    }

    /// <summary>Returns -1 if an instruction writes no local and otherwise the local.</summary>
    public int Writes(int at)
    {
        return _writes[at];
    }

    public IReadOnlyList<int> Next(int at)
    {
        return _next[at];
    }

    private void Raised()
    {
        foreach (var handler in _body.ExceptionHandlers)
        {
            var from = PositionOf(handler.TryStart) ?? 0;
            var until = PositionOf(handler.TryEnd) ?? _code.Count;
            var receives = PositionOf(handler.HandlerStart)
                           ?? throw new EmissionException("A receiver begins at no instruction of its body.");
            var filters = handler.FilterStart is { } filter ? PositionOf(filter) : null;

            for (var at = from; at < until; at++)
            {
                _next[at].Add(receives);
                if (filters is { } filtered) _next[at].Add(filtered);
            }

            if (filters is null) continue;

            for (var at = filters.Value; at < _code.Count; at++)
                if (_code[at].OpCode.Code is CilCode.Endfilter)
                {
                    _next[at].Add(receives);
                    _next[at].Add(filters.Value);

                    break;
                }
        }
    }

    private void Finished()
    {
        List<(int From, int Until, int Opens, int Closes)> finallies = [];
        foreach (var handler in _body.ExceptionHandlers)
            if (handler.HandlerType is CilExceptionHandlerType.Finally)
                finallies.Add((
                    PositionOf(handler.TryStart) ?? 0,
                    PositionOf(handler.TryEnd) ?? _code.Count,
                    PositionOf(handler.HandlerStart) ?? _code.Count,
                    PositionOf(handler.HandlerEnd) ?? _code.Count));

        if (finallies.Count == 0) return;

        for (var at = 0; at < _code.Count; at++)
        {
            if (_code[at].OpCode.Code is not (CilCode.Leave or CilCode.Leave_S)) continue;
            if (_code[at].Operand is not ICilLabel left || PositionOf(left) is not { } landed) continue;

            var crossed = finallies
                .Where(run => at >= run.From && at < run.Until && (landed < run.From || landed >= run.Until))
                .OrderBy(run => run.Until - run.From)
                .ToList();

            for (var run = 0; run < crossed.Count; run++)
            {
                var next = run + 1 < crossed.Count ? crossed[run + 1].Opens : landed;
                foreach (var ends in Ending(crossed[run].Opens, crossed[run].Closes))
                    if (!_next[ends].Contains(next))
                        _next[ends].Add(next);
            }
        }
    }

    private IEnumerable<int> Ending(int opens, int closes)
    {
        for (var at = opens; at < closes; at++)
        {
            if (_code[at].OpCode.Code is not CilCode.Endfinally) continue;

            var own = true;
            foreach (var handler in _body.ExceptionHandlers)
            {
                var inner = PositionOf(handler.HandlerStart) ?? _code.Count;
                var innerCloses = PositionOf(handler.HandlerEnd) ?? _code.Count;
                if (inner > opens && at >= inner && at < innerCloses && innerCloses <= closes) own = false;
            }

            if (own) yield return at;
        }
    }

    private int? PositionOf(ICilLabel? label)
    {
        return label is not null && _at.TryGetValue(label.Offset, out var at) ? at : null;
    }
}
