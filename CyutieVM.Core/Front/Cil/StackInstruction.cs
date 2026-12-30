using CyutieVM.Core.Values;

namespace CyutieVM.Core.Front.Cil;

internal readonly struct StackInstruction
{
    public StackInstruction(StackOp op, int arg = 0, Value operand = default, object? payload = null)
    {
        Op = op;
        Arg = arg;
        Operand = operand;
        Payload = payload;
    }

    public StackOp Op { get; }

    /// <summary>Gets the local slot, argument index, branch target or metadata token.</summary>
    public int Arg { get; }

    public Value Operand { get; }

    public object? Payload { get; }

    public override string ToString()
    {
        return $"{Op} {Arg}";
    }
}
