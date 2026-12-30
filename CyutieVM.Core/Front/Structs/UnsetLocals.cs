using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Cil;

namespace CyutieVM.Core.Front.Structs;

/// <summary>Finds the struct locals a method may reach while they still hold the zeros they start with.</summary>
internal sealed class UnsetLocals
{
    private readonly CilMethodBody _body;
    private readonly CilInstructionCollection _code;
    private readonly (int Start, int End, int[] Entries)[] _protected;

    public UnsetLocals(CilMethodBody body)
    {
        _body = body ?? throw new ArgumentNullException(nameof(body));
        _code = body.Instructions;
        _protected = [.. body.ExceptionHandlers.Select(Entered)];
    }

    /// <summary>Determines whether a path from the start mentions a local before it sets the whole of it.</summary>
    public bool Contains(CilLocalVariable local)
    {
        var reached = new bool[_code.Count];
        Stack<int> pending = new([0]);
        while (pending.TryPop(out var at))
        {
            if (at < 0 || at >= _code.Count || reached[at]) continue;

            reached[at] = true;
            foreach (var region in _protected.Where(region => at >= region.Start && at < region.End))
            foreach (var entry in region.Entries)
                pending.Push(entry);

            if (IsMention(at, local))
            {
                if (!IsSetWhole(at)) return true;

                continue;
            }

            foreach (var next in CilFlow.Positions(_code, at))
                pending.Push(next);
        }

        return false;
    }

    private bool IsMention(int at, CilLocalVariable local)
    {
        var instruction = _code[at];

        return (instruction.IsLdloc() || instruction.IsStloc() || IsAddress(instruction))
               && instruction.GetLocalVariable(_body.LocalVariables) == local;
    }

    private bool IsSetWhole(int at)
    {
        return _code[at].IsStloc()
               || IsAddress(_code[at]) && at + 1 < _code.Count && _code[at + 1].OpCode.Code is CilCode.Initobj;
    }

    private static bool IsAddress(CilInstruction instruction)
    {
        return instruction.OpCode.Code is CilCode.Ldloca or CilCode.Ldloca_S;
    }

    private (int Start, int End, int[] Entries) Entered(CilExceptionHandler handler)
    {
        ICilLabel?[] entries = [handler.FilterStart, handler.HandlerStart];

        return (CilFlow.IndexOf(_code, handler.TryStart!), EndOf(handler.TryEnd!),
            [.. entries.OfType<ICilLabel>().Select(entry => CilFlow.IndexOf(_code, entry))]);
    }

    private int EndOf(ICilLabel end)
    {
        return CilFlow.IndexOf(_code, end) is >= 0 and var at ? at : _code.Count;
    }
}
