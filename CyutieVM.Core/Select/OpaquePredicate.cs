using CyutieVM.Core.Crypto.Primitives;
using CyutieVM.Core.Protection.Mba;
using CyutieVM.Core.Select.Sets;
using CyutieVM.Core.Values;
using CyutieVM.Core.Vm;

namespace CyutieVM.Core.Select;

/// <summary>Builds flag setters whose outcome is known only at build time.</summary>
internal static class OpaquePredicate
{
    private static readonly ulong[] Conjunction = [0, 0, 0, 1];

    private static readonly ulong[] Probe =
    [
        0, 1, unchecked((ulong)-1L), 255, unchecked((ulong)long.MinValue), 0x0123456789ABCDEF,
        0xFEDCBA9876543210, 1UL << 32
    ];

    private const long WidestCoefficient = 8;

    private const ulong Magnitudes = int.MaxValue;

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<
        (bool Disjunction, bool Disparity), IReadOnlyList<ZeroIdentity>> Catalogues = new();

    /// <summary>
    ///     Writes the setter for an always taken edge into two of the free registers. Returns <c>null</c> to leave the
    ///     site unchanged.
    /// </summary>
    public static (List<Instruction> Setter, BranchSense Outcome, OpaqueFamily Family)? Force(
        SetEncoder? spelling,
        RegisterLayout file,
        IReadOnlyList<byte> free,
        int share,
        ulong seed,
        int site,
        IReadOnlyList<(byte Register, ulong Zero)>? correlated = null)
    {
        if (seed == 0 || free.Count < 2 || share <= 0) return null;

        var draw = SeededRandom.Hash(seed, (ulong)site);
        if (draw % 100 >= (ulong)Math.Min(share, 100)) return null;

        var catalogue = Catalogue(spelling);
        if (catalogue.Count == 0) return null;

        var identity = catalogue[(int)(draw / 100 % (ulong)catalogue.Count)];
        if (identity.Terms.Count < 2) return null;

        var (sum, term) = Scratch(free, draw);
        var (x, y) = Sources(file, free, sum, term, draw);
        List<Instruction> written = [];

        foreach (var (at, position) in Ordered(identity.Terms.Count, draw))
        {
            var (coefficient, function) = identity.Terms[at];
            var into = position == 0 ? sum : term;

            if (!Build(written, spelling, into, function.Name, x, y, file.Zero)) return null;
            if (!Scale(written, into, coefficient)) return null;
            if (position > 0) written.Add(Isa.Add(Operand.Reg(sum), Operand.Reg(term)));
        }

        // The sum is zero here.
        var family = Correlate(written, spelling, sum, term, file.Zero, free, correlated, draw)
            ? OpaqueFamily.Correlated
            : (draw & 24) switch
            {
                8 => OpaqueFamily.Stepped,
                16 or 24 => OpaqueFamily.Varying,
                _ => OpaqueFamily.Identity
            };

        if (family == OpaqueFamily.Stepped)
            written.Add(Isa.Add(
                Operand.Reg(sum), Operand.Imm(Value.I64(-((long)(draw / 11 % Magnitudes) + 1)))));
        else if (family == OpaqueFamily.Varying)
            Vary(written, sum, term, x, file.Zero, draw);

        var outcome = family is OpaqueFamily.Stepped or OpaqueFamily.Varying
            ? BranchSense.Less
            : BranchSense.Equal;

        // The jump reads the flags of the last instruction. Only an identity with more than one term is guaranteed to
        // end with an add.
        return Isa.IsFlagSetter(written[^1]) ? (written, outcome, family) : null;
    }

    private static void Vary(
        List<Instruction> written, byte sum, byte term, byte x, byte zero, ulong draw)
    {
        written.Add(Isa.Clear(Operand.Reg(term), Operand.Reg(zero)));
        written.Add(Isa.Add(Operand.Reg(term), Operand.Imm(Value.I64((long)(draw / 7 % Magnitudes) + 1))));
        written.Add(Isa.And(Operand.Reg(term), Operand.Reg(x)));
        written.Add(Isa.Not(Operand.Reg(term)));
        written.Add(Isa.Add(Operand.Reg(sum), Operand.Reg(term)));
    }

    private static bool Correlate(
        List<Instruction> written,
        SetEncoder? spelling,
        byte sum,
        byte term,
        byte zero,
        IReadOnlyList<byte> free,
        IReadOnlyList<(byte Register, ulong Zero)>? correlated,
        ulong draw)
    {
        if (correlated is null) return false;

        // The sum and term registers no longer hold the analyzed value and free registers never held it.
        List<(byte Register, ulong Mask)> readable = [];
        foreach (var (register, mask) in correlated)
            if (mask != 0 && register != sum && register != term && register != zero
                && !free.Contains(register))
                readable.Add((register, mask));

        if (readable.Count == 0) return false;

        var (source, masked) = readable[(int)(draw / 19 % (ulong)readable.Count)];

        if (Holder(free, sum, term, source, zero) is { } holder
            && VariantResult(written, spelling, sum, term, holder, source, masked, zero))
            return true;

        written.Add(Isa.Clear(Operand.Reg(term), Operand.Reg(zero)));
        written.Add(Isa.Add(Operand.Reg(term), Operand.Imm(Value.I64(unchecked((long)masked)))));
        written.Add(Isa.And(Operand.Reg(term), Operand.Reg(source)));
        written.Add(Isa.Add(Operand.Reg(sum), Operand.Reg(term)));

        return true;
    }

    private static byte? Holder(
        IReadOnlyList<byte> free, byte sum, byte term, byte source, byte zero)
    {
        foreach (var register in free)
            if (register != sum && register != term && register != source && register != zero)
                return register;

        return null;
    }

    private static bool VariantResult(
        List<Instruction> written, SetEncoder? spelling, byte sum, byte term, byte holder, byte source,
        ulong masked, byte zero)
    {
        var basis = BitwiseBasis.Functions;
        ulong[] coefficients;
        try
        {
            coefficients = LinearMbaEngine.Solve([.. basis.Select(one => one.Table)], Conjunction);
        }
        catch (InvalidOperationException)
        {
            return false;
        }

        List<(ulong Coefficient, BitwiseFunction Function)> terms = [];
        for (var at = 0; at < basis.Length; at++)
        {
            if (coefficients[at] == 0) continue;
            if (!Affordable(coefficients[at])) return false;

            terms.Add((coefficients[at], basis[at]));
        }

        if (terms.Count < 2 || !Agrees(terms)) return false;

        var held = written.Count;
        written.Add(Isa.Clear(Operand.Reg(holder), Operand.Reg(zero)));
        written.Add(Isa.Add(Operand.Reg(holder), Operand.Imm(Value.I64(unchecked((long)masked)))));

        foreach (var (coefficient, function) in terms)
        {
            if (!Build(written, spelling, term, function.Name, holder, source, zero)
                || !Scale(written, term, coefficient))
            {
                written.RemoveRange(held, written.Count - held);

                return false;
            }

            written.Add(Isa.Add(Operand.Reg(sum), Operand.Reg(term)));
        }

        return true;
    }

    private static bool Agrees(IReadOnlyList<(ulong Coefficient, BitwiseFunction Function)> terms)
    {
        foreach (var x in Probe)
        foreach (var y in Probe)
        {
            var sum = 0UL;
            foreach (var (coefficient, function) in terms)
                sum = unchecked(sum + coefficient * function.Apply(x, y));

            if (sum != (x & y)) return false;
        }

        return true;
    }

    private static IReadOnlyList<ZeroIdentity> Catalogue(SetEncoder? spelling)
    {
        var probe = Operand.Reg(0);
        var key = (Isa.Or(spelling, probe, probe) is not null,
                   Isa.Xor(spelling, probe, probe) is not null);

        return Catalogues.GetOrAdd(key, requested => ZeroIdentity.Enumerate(FindWritable(spelling), Affordable));
    }

    private static BitwiseFunction[] FindWritable(SetEncoder? spelling)
    {
        var disjunction = Isa.Or(spelling, Operand.Reg(0), Operand.Reg(0)) is not null;
        var disparity = Isa.Xor(spelling, Operand.Reg(0), Operand.Reg(0)) is not null;

        return [.. BitwiseBasis.Functions.Where(function => function.Name switch
        {
            "x|y" or "~(x|y)" => disjunction,
            "x^y" or "~(x^y)" => disparity,
            _ => true
        })];
    }

    private static bool Affordable(ulong coefficient)
    {
        var signed = unchecked((long)coefficient);
        if (signed == long.MinValue) return false;

        var magnitude = Math.Abs(signed);

        return magnitude > 0 && magnitude <= WidestCoefficient && (magnitude & (magnitude - 1)) == 0;
    }

    private static bool Build(
        List<Instruction> written, SetEncoder? spelling, byte into, string name, byte x, byte y, byte zero)
    {
        switch (name)
        {
            case "x": return Load(written, spelling, into, Operand.Reg(x), zero);
            case "y": return Load(written, spelling, into, Operand.Reg(y), zero);
            case "~0":
                written.Add(Isa.Clear(Operand.Reg(into), Operand.Reg(zero)));
                written.Add(Isa.Not(Operand.Reg(into)));
                return true;

            case "~x":
                if (!Load(written, spelling, into, Operand.Reg(x), zero)) return false;
                written.Add(Isa.Not(Operand.Reg(into)));
                return true;

            case "~y":
                if (!Load(written, spelling, into, Operand.Reg(y), zero)) return false;
                written.Add(Isa.Not(Operand.Reg(into)));
                return true;

            case "x&y":
                if (!Load(written, spelling, into, Operand.Reg(x), zero)) return false;
                written.Add(Isa.And(Operand.Reg(into), Operand.Reg(y)));
                return true;

            case "~(x&y)":
                if (!Load(written, spelling, into, Operand.Reg(x), zero)) return false;
                written.Add(Isa.And(Operand.Reg(into), Operand.Reg(y)));
                written.Add(Isa.Not(Operand.Reg(into)));
                return true;

            case "~x&y":
                if (!Load(written, spelling, into, Operand.Reg(x), zero)) return false;
                written.Add(Isa.Not(Operand.Reg(into)));
                written.Add(Isa.And(Operand.Reg(into), Operand.Reg(y)));
                return true;

            case "x&~y":
                if (!Load(written, spelling, into, Operand.Reg(y), zero)) return false;
                written.Add(Isa.Not(Operand.Reg(into)));
                written.Add(Isa.And(Operand.Reg(into), Operand.Reg(x)));
                return true;

            case "x|y" or "~(x|y)":
                if (!Load(written, spelling, into, Operand.Reg(x), zero)) return false;
                if (Isa.Or(spelling, Operand.Reg(into), Operand.Reg(y)) is not { } disjunction) return false;
                written.Add(disjunction);
                if (name == "~(x|y)") written.Add(Isa.Not(Operand.Reg(into)));
                return true;

            case "x^y" or "~(x^y)":
                if (!Load(written, spelling, into, Operand.Reg(x), zero)) return false;
                if (Isa.Xor(spelling, Operand.Reg(into), Operand.Reg(y)) is not { } disparity) return false;
                written.Add(disparity);
                if (name == "~(x^y)") written.Add(Isa.Not(Operand.Reg(into)));
                return true;

            default: return false;
        }
    }

    private static bool Load(
        List<Instruction> written, SetEncoder? spelling, byte into, Operand source, byte zero)
    {
        if (Isa.Move(spelling, Operand.Reg(into), source) is { } overwrite)
        {
            written.Add(overwrite);
            return true;
        }

        written.Add(Isa.Clear(Operand.Reg(into), Operand.Reg(zero)));
        written.Add(Isa.Add(Operand.Reg(into), source));

        return true;
    }

    private static bool Scale(List<Instruction> written, byte into, ulong coefficient)
    {
        var signed = unchecked((long)coefficient);
        if (signed == 1) return true;
        if (!Affordable(coefficient)) return false;

        if (signed < 0)
        {
            written.Add(Isa.Not(Operand.Reg(into)));
            written.Add(Isa.Add(Operand.Reg(into), Operand.Imm(Value.I64(1))));
        }

        // Every instruction set can add a register to itself.
        for (var doubling = Math.Abs(signed); doubling > 1; doubling /= 2)
            written.Add(Isa.Add(Operand.Reg(into), Operand.Reg(into)));

        return true;
    }

    private static IEnumerable<(int At, int Position)> Ordered(int count, ulong draw)
    {
        var start = (int)(draw / 17 % (ulong)count);
        var backwards = (draw & 32) == 0;

        for (var position = 0; position < count; position++)
        {
            var step = backwards ? count - position : position;
            yield return ((start + step) % count, position);
        }
    }

    private static (byte Sum, byte Term) Scratch(IReadOnlyList<byte> free, ulong draw)
    {
        var sum = (int)(draw / 5 % (ulong)free.Count);
        var term = (int)(draw / 7 % (ulong)(free.Count - 1));
        if (term >= sum) term++;

        return (free[sum], free[term]);
    }

    private static (byte X, byte Y) Sources(
        RegisterLayout file, IReadOnlyList<byte> free, byte sum, byte term, ulong draw)
    {
        // A register the method never writes is always zero and would let the identity be folded.
        List<byte> readable = [];
        foreach (var register in file.Allocatable)
            if (register != sum && register != term && !free.Contains(register))
                readable.Add(register);

        if (readable.Count < 2)
            foreach (var register in file.Allocatable)
                if (register != sum && register != term && !readable.Contains(register))
                    readable.Add(register);

        var x = (int)(draw / 13 % (ulong)readable.Count);
        var y = (int)(draw / 3 % (ulong)(readable.Count - 1));
        if (y >= x) y++;

        return (readable[x], readable[y]);
    }
}
