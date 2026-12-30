using CyutieVM.Core.EGraph;
using CyutieVM.Core.Select.Sets;
using CyutieVM.Core.Values;
using CyutieVM.Core.Vm;

namespace CyutieVM.Core.Select;

/// <summary>Writes one expression over a value as instructions of this build's set.</summary>
internal sealed class TermWriter
{
    private readonly byte _destination;
    private readonly RegisterLayout _layout;
    private readonly byte _scratch;
    private readonly SetEncoder? _spelling;
    private readonly Value _word;
    private readonly List<Instruction> _written = [];

    private bool _scratchLive;

    public TermWriter(
        RegisterLayout layout, byte destination, byte scratch, Value word, SetEncoder? spelling = null)
    {
        _layout = layout;
        _destination = destination;
        _scratch = scratch;
        _word = word;
        _spelling = spelling;
    }

    public IReadOnlyList<Instruction> Write(Term term)
    {
        _written.Clear();
        _scratchLive = false;
        Into(term, _destination);

        return _written;
    }

    private void Into(Term term, byte register)
    {
        if (term.Operation is not { } operation)
        {
            Overwrite(register, term.IsLiteral ? Operand.Imm(Value.I64(unchecked((long)term.Constant))) : Operand.Imm(_word));

            return;
        }

        Into(term.Left!, register);

        // There is one scratch register. A term that needs two is refused because a spill would access memory in the
        // middle of a decode.
        if (term.Right is not { } right || Unary(operation))
        {
            Apply(operation, register, null);

            return;
        }

        if (right.Operation is null && right.IsLiteral)
        {
            Apply(operation, register, Operand.Imm(Value.I64(unchecked((long)right.Constant))));

            return;
        }

        if (_scratchLive || _scratch == register)
            throw new NotSupportedException(
                "This term needs two words live at once and this writer has one. It is a term for a backend and cannot "
                + "be a decode spliced into a finished stream.");

        _scratchLive = true;
        Into(right, _scratch);
        Apply(operation, register, Operand.Reg(_scratch));
        _scratchLive = false;
    }

    private static bool Unary(ENodeOp operation)
    {
        return operation == ENodeOp.Not;
    }

    private void Apply(ENodeOp operation, byte register, Operand? source)
    {
        var destination = Operand.Reg(register);
        switch (operation)
        {
            case ENodeOp.Add:
                _written.Add(Isa.Add(destination, source!.Value));
                break;
            case ENodeOp.Sub:
                _written.Add(Isa.Not(destination));
                _written.Add(Isa.Add(destination, source!.Value));
                _written.Add(Isa.Not(destination));
                break;
            case ENodeOp.And:
                _written.Add(Isa.And(destination, source!.Value));
                break;
            case ENodeOp.Not:
                _written.Add(Isa.Not(destination));
                break;
            case ENodeOp.Shl:
                _written.Add(Isa.ShiftLeft(destination, source!.Value));
                break;
            case ENodeOp.Shr:
                _written.Add(Isa.ShiftRight(destination, source!.Value));
                break;
            case ENodeOp.Or:
                Or(destination, source!.Value);
                break;
            case ENodeOp.Xor:
                Xor(destination, source!.Value);
                break;
            case ENodeOp.Mul:
                _written.Add(Isa.Multiply(_spelling, destination, source!.Value)
                             ?? throw new NotSupportedException(
                                 "This build's set has no multiply and this machine's own is a loop over every bit of "
                                 + "a word and not a sequence."));
                break;
            default:
                throw new NotSupportedException(
                    $"This writes an expression over a word and was given {operation} that belongs to a method and not "
                    + "to a decode.");
        }
    }

    private void Or(Operand destination, Operand source)
    {
        if (Isa.Or(_spelling, destination, source) is { } one)
        {
            _written.Add(one);

            return;
        }

        if (source.Kind != OperandKind.Register)
            throw new NotSupportedException(
                "A disjunction this machine synthesizes complements both operands. The second has to be a register and "
                + "not an immediate.");

        _written.Add(Isa.Not(destination));
        _written.Add(Isa.Not(source));
        _written.Add(Isa.And(destination, source));
        _written.Add(Isa.Not(destination));
    }

    private void Xor(Operand destination, Operand source)
    {
        if (Isa.Xor(_spelling, destination, source) is { } one)
        {
            _written.Add(one);

            return;
        }

        throw new NotSupportedException(
            "This build's set has no exclusive or. The synthesis of one needs a word stored beyond the two this writer "
            + "has.");
    }

    private void Overwrite(byte register, Operand value)
    {
        if (Isa.Move(_spelling, Operand.Reg(register), value) is { } overwrite)
        {
            _written.Add(overwrite);

            return;
        }

        _written.Add(Isa.Clear(Operand.Reg(register), Operand.Reg(_layout.Zero)));
        _written.Add(Isa.Add(Operand.Reg(register), value));
    }
}
