using CyutieVM.Core.Crypto.Primitives;
using CyutieVM.Core.Values;
using CyutieVM.Core.Vm;

namespace CyutieVM.Core.Select;

/// <summary>Writes and recognizes always taken edges made of a flag setter and a jump.</summary>
internal static class UnconditionalJump
{
    private const ulong Magnitudes = int.MaxValue;

    public static (Instruction? Setter, BranchSense Jump) Draw(
        IReadOnlyList<BranchSense> jumps, byte zero, ulong seed, int site)
    {
        var spellings = Spellings(jumps);
        if (spellings.Count == 0)
            throw new NotSupportedException(
                "No jump in this set transfers on any outcome and an always taken edge cannot be written.");

        var draw = SeededRandom.Hash(seed, (ulong)site);
        var (forced, jump) = spellings[(int)(draw % (ulong)spellings.Count)];

        return (Setter(forced, zero, draw), jump);
    }

    /// <summary>Chooses a jump of this set that is taken on an outcome. Returns <c>null</c> if there is none.</summary>
    public static BranchSense? TakenOn(
        IReadOnlyList<BranchSense> jumps, BranchSense outcome, ulong seed, int site)
    {
        List<BranchSense> taken = [];
        foreach (var jump in jumps)
            if (jump == BranchSense.Always || BranchSenses.FiresOn(jump, outcome))
                taken.Add(jump);

        if (taken.Count == 0) return null;

        return taken[(int)(SeededRandom.Hash(seed, (ulong)site, 1) % (ulong)taken.Count)];
    }

    public static bool AlwaysTaken(Instruction? setter, Instruction jump, byte zero)
    {
        if (Isa.SenseOf(jump) is not { } sense) return false;
        if (sense == BranchSense.Always) return true;
        if (setter is not { } guard || !Isa.IsFlagSetter(guard)) return false;
        if (guard.Dst.Kind != OperandKind.Register || guard.Dst.Register != zero) return false;
        if (!guard.HasSrc) return false;

        return Forced(guard.Src, zero) is { } outcome && BranchSenses.FiresOn(sense, outcome);
    }

    private static List<(BranchSense Forced, BranchSense Jump)> Spellings(IReadOnlyList<BranchSense> jumps)
    {
        List<(BranchSense, BranchSense)> free = [];
        List<(BranchSense, BranchSense)> guarded = [];
        foreach (var jump in jumps)
        {
            if (jump == BranchSense.Always)
            {
                free.Add((BranchSense.Never, jump));
                continue;
            }

            foreach (var outcome in BranchSenses.Outcomes)
                if (BranchSenses.FiresOn(jump, outcome))
                    guarded.Add((outcome, jump));
        }

        return free.Count > 0 ? free : guarded;
    }

    private static Instruction? Setter(BranchSense forced, byte zero, ulong draw)
    {
        var magnitude = (long)(draw / 3 % Magnitudes) + 1;

        return forced switch
        {
            BranchSense.Never => null,

            BranchSense.Equal => (draw & 1) == 0
                ? Isa.Add(Operand.Reg(zero), Operand.Reg(zero))
                : Isa.Add(Operand.Reg(zero), Operand.Imm(Value.I64(0))),
            BranchSense.Less => Isa.Add(Operand.Reg(zero), Operand.Imm(Value.I64(-magnitude))),
            BranchSense.Greater => Isa.Add(Operand.Reg(zero), Operand.Imm(Value.I64(magnitude))),
            _ => throw new NotSupportedException(
                $"An always taken edge cannot force {BranchSenses.NameOf(forced)} because it is not a comparison "
                + "outcome.")
        };
    }

    private static BranchSense? Forced(Operand source, byte zero)
    {
        if (source.Kind == OperandKind.Register)
            return source.Register == zero ? BranchSense.Equal : null;

        if (source.Kind != OperandKind.Immediate || source.Immediate.Tag != ValueTag.I64) return null;

        var literal = source.Immediate.AsI64();

        return literal < 0 ? BranchSense.Less : literal == 0 ? BranchSense.Equal : BranchSense.Greater;
    }
}
