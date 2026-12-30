using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Front.Cil.Extensions;
using CyutieVM.Core.Front.Ssa;
using CyutieVM.Core.Passes;

namespace CyutieVM.Core.Compile.Shaping.Blocks;

/// <summary>Writes the loops of one body several times in a row. Each copy keeps the exit test.</summary>
internal sealed class LoopCopier
{
    private const int MostInstructions = 120;

    /// <summary>The most copies tried to find out whether a loop has a fixed count.</summary>
    private const int MostTurns = 18;

    private readonly MethodDefinition _method;
    private readonly CilMethodBody _body;
    private readonly CodeCopier _copier;
    private readonly HashSet<CilInstruction> _done = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<CilInstruction> _open = new(ReferenceEqualityComparer.Instance);

    public LoopCopier(MethodDefinition method)
    {
        _method = method;
        _body = method.CilMethodBody ?? throw new ArgumentException($"{method} has no body.", nameof(method));
        _copier = new CodeCopier(_body);
    }

    /// <summary>Gets how many loops have a fixed count and are gone.</summary>
    public int Unrolled { get; private set; }

    /// <summary>Gets how many loops are left with more than one copy.</summary>
    public int Copied { get; private set; }

    /// <summary>Writes out the loops with a fixed count and returns the number of instructions added.</summary>
    public int Unroll(int room)
    {
        return Change(room, (first, last, most) =>
        {
            if (FindTurns(first, last, Math.Min(most, MostTurns)) is not { } turns)
            {
                _open.Add(_body.Instructions[first]);

                return;
            }

            if (turns > 1) Write(first, last, turns);
            Unrolled++;

            // The counter of this loop is known now and may decide how often an inner one runs.
            _done.ExceptWith(_open);
            _open.Clear();
        });
    }

    /// <summary>Copies the loops that are left and returns the number of instructions added.</summary>
    public int Copy(int room, Random draw)
    {
        _done.ExceptWith(_open);
        _open.Clear();

        return Change(room, (first, last, most) =>
        {
            Write(first, last, Math.Min(most, 2 + draw.Next(3)));
            Copied++;
        });
    }

    // Goes from the innermost loops outwards.
    private int Change(int room, Action<int, int, int> change)
    {
        var code = _body.Instructions;
        code.ExpandMacros();
        var before = code.Count;
        while (FindLoop() is var (first, last))
        {
            _done.Add(code[first]);
            var most = 1 + (room - (code.Count - before)) / (last - first + 1);
            if (most >= 2) change(first, last, most);
        }

        code.OptimizeMacros();

        return code.Count - before;
    }

    // The code after an await or a yield enters its loop in the middle. Such a loop has two entries and stays as it is.
    // A loop is everything from the target of a backward branch to the last branch that goes there.
    private (int First, int Last)? FindLoop()
    {
        var code = _body.Instructions;
        code.CalculateOffsets();
        Dictionary<int, int> ends = [];
        for (var at = 0; at < code.Count; at++)
            foreach (var label in code[at].Labels())
                if (CilFlow.IndexOf(code, label) is var target and >= 0 && target <= at)
                    ends[target] = at;

        (int First, int Last)? found = null;
        foreach (var (first, last) in ends)
            if (!_done.Contains(code[first]) && last - first < MostInstructions
                && (found is not { } held || last - first < held.Last - held.First)
                && _copier.FindEntry(first, last) is not null)
                found = (first, last);

        return found;
    }

    // A last copy that is never reached proves that the loop ends before it.
    private int? FindTurns(int first, int last, int most)
    {
        if (most < 3) return null;

        var code = _body.Instructions;
        var saved = code.Select(instruction => (instruction, instruction.OpCode, instruction.Operand)).ToArray();
        var locals = _body.LocalVariables.Count;
        var handlers = _body.ExceptionHandlers.ToArray();
        var starts = _copier.Write(first, last, most).Select(copy => copy[0]).ToArray();
        try
        {
            code.CalculateOffsets();
            var offsets = starts.Select(start => start.Offset).ToArray();
            var end = code[code.IndexOf(starts[0]) + (code.Count - saved.Length) + (last - first)].Offset;
            var cfg = EchoCfg.Build(_method);
            new PassManager(Compiler.OptimizationPipeline).Run(cfg, SsaBuilder.Build(cfg, handlerLocalsInMemory: true));
            var reached = cfg.Blocks.Where(block => block.Offset >= offsets[0] && block.Offset <= end)
                .Select(block => Array.FindLastIndex(offsets, offset => offset <= block.Offset)).ToHashSet();

            return reached.Count == 0 || reached.Contains(most - 1) ? null : reached.Max() + 1;
        }
        catch (UnsupportedIlException)
        {
            return null;
        }
        finally
        {
            code.Clear();
            foreach (var (instruction, opCode, operand) in saved)
            {
                instruction.Become(opCode, operand);
                code.Add(instruction);
            }

            _body.ExceptionHandlers.Clear();
            foreach (var handler in handlers) _body.ExceptionHandlers.Add(handler);
            while (_body.LocalVariables.Count > locals) _body.LocalVariables.RemoveAt(_body.LocalVariables.Count - 1);
            code.CalculateOffsets();
        }
    }

    private void Write(int first, int last, int copies)
    {
        var written = _copier.Write(first, last, copies);
        foreach (var copy in written.Skip(1))
            for (var at = 0; at < copy.Length; at++)
            {
                if (_done.Contains(written[0][at])) _done.Add(copy[at]);
                if (_open.Contains(written[0][at])) _open.Add(copy[at]);
            }
    }
}
