using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;

namespace CyutieVM.Core.Front.Cil;

internal sealed class StackHeights
{
    private readonly int?[] _values;

    private StackHeights(int?[] held, bool conflicted)
    {
        _values = held;
        Conflicted = conflicted;
    }

    /// <summary>Gets whether some position was reached with two different heights.</summary>
    public bool Conflicted { get; }

    public static StackHeights Of(CilMethodBody body)
    {
        var il = body.Instructions;
        il.CalculateOffsets();

        var held = new int?[il.Count];
        var conflicted = false;
        Queue<int> pending = [];

        void Visit(int index, int height)
        {
            if (index < 0 || index >= il.Count) return;

            if (held[index] is { } known)
            {
                if (known != height) conflicted = true;

                return;
            }

            held[index] = height;
            pending.Enqueue(index);
        }

        Visit(0, 0);
        foreach (var handler in body.ExceptionHandlers)
        {
            if (handler.FilterStart is { } filter) Visit(CilFlow.IndexOf(il, filter), 1);
            if (handler.HandlerStart is not { } start) continue;

            Visit(
                CilFlow.IndexOf(il, start),
                handler.HandlerType is CilExceptionHandlerType.Exception or CilExceptionHandlerType.Filter ? 1 : 0);
        }

        while (pending.Count > 0)
        {
            var index = pending.Dequeue();
            var instruction = il[index];
            var after = instruction.OpCode.Code is CilCode.Leave or CilCode.Leave_S
                ? 0
                : held[index]!.Value - instruction.GetStackPopCount(body) + instruction.GetStackPushCount();

            foreach (var next in CilFlow.Positions(il, index))
                Visit(next, after);
        }

        return new StackHeights(held, conflicted);
    }

    /// <summary>Returns the height before the instruction at a position or null if no path reaches it.</summary>
    public int? At(int index)
    {
        return _values[index];
    }
}
