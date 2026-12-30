using CyutieVM.Core.Select.Fixups;
using CyutieVM.Core.Values;
using CyutieVM.Core.Vm;

namespace CyutieVM.Core.Select.Instructions;

// Enters one of several copies of the same code through a computed jump. The first copy's address can still be found as
// an immediate.
internal sealed partial class CodeGenerator
{
    internal const int DispatchRegisters = 3;

    private readonly List<IReadOnlyList<int>> _cfgDispersedCopies = [];

    /// <summary>
    ///     Jumps to one of two copies of the following code by the low bit of <paramref name="selector" />.
    /// </summary>
    internal (int Base, int Stride) EmitCopyDispatch(byte selector)
    {
        var mask = Scratch();
        var stride = Scratch();
        var target = Scratch();

        // The copies read the selector and its register must stay untouched.
        SafeMoveReg(mask, selector);
        _code.Add(Isa.And(Operand.Reg(mask), Operand.Imm(Value.I64(1))));

        // Negates the bit into zero or all ones.
        _code.Add(Isa.Not(Operand.Reg(mask)));
        Add(mask, Operand.Imm(Value.I64(1)));

        var strideAt = EmitPlaceholderImmediate(stride);
        AndInto(stride, mask);

        var baseAt = EmitPlaceholderImmediate(target);
        Add(target, Operand.Reg(stride));

        EmitUnconditionalJump(Operand.TargetReg(target));

        return (baseAt, strideAt);
    }

    /// <summary>Resolves a placeholder to a method-local address that is relocated with the whole program.</summary>
    internal void CfgResolveCodeAddress(int index, int localAddress)
    {
        var ins = _code[index];
        _code[index] = Isa.Rewrite(ins, Operand.Imm(Value.I64(localAddress)));
        _cfgCodeAddresses.Add(new CodeAddressFixup(index, localAddress));
    }

    internal void CfgResolveLocalDistance(int index, int from, int to)
    {
        _cfgLocalDistances.Add((index, from, to));
        _code[index] = Isa.Rewrite(_code[index], Operand.Imm(Value.I64(to - from)));
    }

    internal bool ScratchAvailable(int count)
    {
        if (_own is null) return true;

        var free = 0;
        for (var probe = _nextScratchCandidate; probe <= _layout.MaxRegister; probe++)
            if (!_usedRegisters.Contains((byte)probe))
                free++;

        return free >= count;
    }

    internal void CfgDeclareCopies(IReadOnlyList<int> localAddresses)
    {
        _cfgDispersedCopies.Add(localAddresses);
    }
}
