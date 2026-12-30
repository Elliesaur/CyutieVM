using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Generate.Emit.Analysis;
using CyutieVM.Core.Generate.Emit.Keys;

namespace CyutieVM.Core.Compile.Shaping.Engine;

internal sealed class OperatorRewriter
{
    private readonly Dictionary<CilInstruction, int> _generations = new(ReferenceEqualityComparer.Instance);
    private readonly int _depth;
    private readonly RewriteTally _tally;

    public OperatorRewriter(int depth, RewriteTally tally)
    {
        if (depth < 1) throw new ArgumentOutOfRangeException(nameof(depth), depth, "A rewrite goes one generation deep at least.");

        _depth = depth;
        _tally = tally;
    }

    /// <summary>Returns <c>null</c> if the instruction is left alone.</summary>
    public StackWidth? Operands(CilInstruction instruction, StackReading reading, int at)
    {
        if (!reading.Reaches(at) || _generations.GetValueOrDefault(instruction) >= _depth) return null;

        var top = reading.Top(at);
        switch (instruction.OpCode.Code)
        {
            case CilCode.Add:
            case CilCode.Sub:
            case CilCode.And:
            case CilCode.Or:
            case CilCode.Xor:
                return reading.DepthBefore(at) >= 2 && top is not StackWidth.Other && top == reading.Below(at)
                    ? top
                    : null;

            case CilCode.Not:
                return reading.DepthBefore(at) >= 1 && top is not StackWidth.Other ? top : null;

            default:
                return null;
        }
    }

    /// <summary>Turns an instruction into the first instruction of a chosen form and returns the rest.</summary>
    public IReadOnlyList<CilInstruction>? Rewrite(
        CilInstruction instruction, StackWidth width, Func<StackWidth, int, CilLocalVariable> temporaries,
        Func<StackWidth, CilLocalVariable> fresh, Random draw, bool linear, int nonlinearPercent, KeyedWords? keys,
        Func<KeyWord, CilLocalVariable>? held, out int nodes)
    {
        nodes = 0;
        if (keys is not null && held is null) throw new ArgumentNullException(nameof(held));

        var op = instruction.OpCode.Code switch
        {
            CilCode.Add => MbaOp.Add,
            CilCode.Sub => MbaOp.Subtract,
            CilCode.And => MbaOp.And,
            CilCode.Or => MbaOp.Or,
            CilCode.Xor => MbaOp.Xor,
            CilCode.Not => MbaOp.Not,
            _ => throw new ArgumentException("This instruction is not one an operator form replaces.", nameof(instruction))
        };

        var unary = op is MbaOp.Not;
        var swapped = !unary && op is not MbaOp.Subtract && draw.Next(2) == 0;
        var x = MbaNode.Of(swapped ? 1 : 0);
        var y = unary ? x : MbaNode.Of(swapped ? 0 : 1);
        if (OperatorForms.Draw(op, x, y, width, draw, nonlinearPercent, keys, linear, _tally) is not { } form) return null;

        _tally.Offer(FormUse.Operator, form);
        nodes = form.Size;

        var derived = _generations.ContainsKey(instruction);
        var first = derived ? fresh(width) : temporaries(width, 0);
        var second = derived ? fresh(width) : temporaries(width, 1);
        var written = new List<CilInstruction>();
        List<MbaLeaf> leaves = [MbaLeaf.Of(first, width, width), MbaLeaf.Of(second, width, width)];
        if (form.ReadsKey)
        {
            leaves.Add(MbaLeaf.Of(held!(keys!.First), StackWidth.Wide, width));
            leaves.Add(MbaLeaf.Of(held!(keys.Second), StackWidth.Wide, width));
        }

        form.Write(written, leaves, width is StackWidth.Wide);

        var generation = form.ReadsKey ? _depth : _generations.GetValueOrDefault(instruction) + 1;
        _generations.Remove(instruction);

        // The upper operand comes off the stack first and the lower one lands in the first local.
        List<CilInstruction> rest = [];
        if (unary)
        {
            instruction.OpCode = CilOpCodes.Stloc;
            instruction.Operand = first;
        }
        else
        {
            instruction.OpCode = CilOpCodes.Stloc;
            instruction.Operand = second;
            rest.Add(new CilInstruction(CilOpCodes.Stloc, first));
        }

        foreach (var emitted in written)
        {
            rest.Add(emitted);
            if (emitted.OpCode.Code is CilCode.Add or CilCode.Sub or CilCode.And or CilCode.Or or CilCode.Xor
                or CilCode.Not)
                _generations[emitted] = generation;
        }

        return rest;
    }
}
