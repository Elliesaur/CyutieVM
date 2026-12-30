using CyutieVM.Core.Compile.Layout;
using CyutieVM.Core.Front.ControlFlow;
using CyutieVM.Core.Front.Ssa;
using CyutieVM.Core.Select.Phi;

namespace CyutieVM.Core.Select.Instructions;

// Finds the registers that a write on a block edge cannot disturb and the ones with proven values.
internal sealed partial class CfgCodeGenerator
{
    private IReadOnlyDictionary<SsaValue, ulong>? _provedZeroBits;

    private List<(byte Register, ulong Zero)> MaskedAcross(Block pred, Block succ, bool arrived)
    {
        if (_hardening is null) return [];

        var proved = ProvedZeroBits();
        if (proved.Count == 0) return [];

        foreach (var (protectedBlocks, _, _) in _finallyRegions)
            if (protectedBlocks.Contains(pred) && !protectedBlocks.Contains(succ))
                return [];

        HashSet<byte> overwritten = [];
        HashSet<SsaValue> held = [];

        if (arrived)
        {
            foreach (var copy in PhiResolver.EdgeCopies(pred, succ, _ssa))
                if (HomeOf(copy.Dst) is { IsRegister: true } home)
                    overwritten.Add((byte)home.Index);

            foreach (var value in _allocation.LiveIn(succ))
                held.Add(value);
        }

        foreach (var value in _allocation.LiveOut(pred))
            if (!_allocation.Registers.TryGetValue(value, out var home) || !overwritten.Contains(home))
                held.Add(value);

        Dictionary<byte, ulong> masks = [];
        HashSet<byte> shared = [];

        foreach (var value in held)
        {
            if (!_allocation.Registers.TryGetValue(value, out var home)) continue;
            if (!proved.TryGetValue(value, out var zero)) continue;
            if (!masks.TryAdd(home, zero)) shared.Add(home);
        }

        List<(byte Register, ulong Zero)> result = [];
        foreach (var register in _gen.Registers.Allocatable)
            if (!shared.Contains(register) && masks.TryGetValue(register, out var zero))
                result.Add((register, zero));

        return result;
    }

    private IReadOnlyDictionary<SsaValue, ulong> ProvedZeroBits()
    {
        if (_provedZeroBits is not null) return _provedZeroBits;

        var known = MethodKnownBits.Compute(_ssa, _blockCodes);
        Dictionary<SsaValue, ulong> proved = [];
        foreach (var (_, bc) in _blockCodes)
        foreach (var (value, _) in bc.Outputs)
        {
            var zero = known.ZeroOf(value);
            if (zero != 0) proved[value] = zero;
        }

        return _provedZeroBits = proved;
    }

    private List<byte> FreeAcross(Block pred, Block succ)
    {
        // Test the hardening setting and not the seed. A build has a seed even when it does not harden.
        if (_hardening is null) return [];

        HashSet<byte> taken = [.. _gen.Registers.Reserved, .. _gen.Registers.Protocol];

        foreach (var value in _allocation.LiveOut(pred))
            if (_allocation.Registers.TryGetValue(value, out var home))
                taken.Add(home);

        foreach (var value in _allocation.LiveIn(succ))
            if (_allocation.Registers.TryGetValue(value, out var home))
                taken.Add(home);

        if (_convention is { } convention)
        {
            foreach (var (register, _) in convention.CalleeSaved) taken.Add(register);
            if (convention.ReturnValue.Kind == LocationKind.Register)
                taken.Add(convention.ReturnValue.Register);
            foreach (var argument in convention.Arguments)
                if (argument.Kind == LocationKind.Register)
                    taken.Add(argument.Register);
        }

        List<byte> free = [];
        foreach (var register in _gen.Registers.Allocatable)
            if (!taken.Contains(register))
                free.Add(register);

        return free;
    }
}
