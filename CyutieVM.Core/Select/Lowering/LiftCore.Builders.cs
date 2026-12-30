using System.Globalization;
using CyutieVM.Core.EGraph;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Select.Lowering.Builders;
using CyutieVM.Core.Values;
using CyutieVM.Core.Vm;
using CyutieVM.Core.Vm.Heap;

namespace CyutieVM.Core.Select.Lowering;

// A builder that this compile owns emits nothing until its text is requested. Its token must never be passed as a
// number. TrackedBuilderSites claims only straight line lifetimes.
internal sealed partial class LiftCore
{
    private const string TrueWord = "True";

    private const string FalseWord = "False";

    private readonly Dictionary<EClassId, List<BuilderPart>> _builders = [];

    private readonly Dictionary<long, int> _literalLengthOf = [];

    private int _buildersMade;

    internal int? DigitRoutineIndex { get; set; }

    internal int? SignedDigitRoutineIndex { get; set; }

    internal void NoteLiteralRunLength(long run, int length)
    {
        _literalLengthOf[run] = length;
    }

    internal EClassId EmitOwnedBuilder()
    {
        var token = EmitConst(Value.I64(long.MinValue + _buildersMade++));
        _builders[token] = [];

        return token;
    }

    internal bool IsTrackedBuilder(EClassId value)
    {
        return _builders.ContainsKey(value);
    }

    private void RefuseTrackedBuilders(EClassId[] args)
    {
        foreach (var argument in args)
            if (_builders.ContainsKey(argument))
                throw new UnsupportedIlException(null,
                    "A host call here receives a string builder this compile owns before its text is built. There is "
                    + "nothing to give the host.");
    }

    private long? ConstantOf(EClassId value)
    {
        var settled = Graph.Find(value);

        foreach (var node in Graph.Classes()[settled])
            if (node.Op == ENodeOp.Const && node.Constant.Tag == ValueTag.I64)
                return node.Constant.AsI64();

        return null;
    }

    internal EClassId? AppendCharacter(EClassId builder, EClassId value)
    {
        if (!_builders.TryGetValue(builder, out var parts)) return null;

        parts.Add(ConstantOf(value) is { } character && character is >= 0 and <= char.MaxValue
            ? BuilderPart.Resolved([(char)character])
            : BuilderPart.Character(value));

        return builder;
    }

    internal EClassId? AppendTruth(EClassId builder, EClassId value)
    {
        if (!_builders.TryGetValue(builder, out var parts)) return null;

        if (ConstantOf(value) is 0 or 1)
        {
            var settled = ConstantOf(value) == 1 ? TrueWord : FalseWord;
            parts.Add(BuilderPart.Resolved(settled.ToCharArray()));

            return builder;
        }

        parts.Add(BuilderPart.Truth(value));

        return builder;
    }

    internal EClassId? AppendNumber(EClassId builder, EClassId value, int most, long mask, long signBit)
    {
        if (!_builders.TryGetValue(builder, out var parts)) return null;

        // The host decides how many cells a sign takes and the run is sized for the most it could be.
        if (signBit != 0) most += TextLayout.SignCharacterCells;

        if (ConstantOf(value) is { } read)
            return AddNumberParts(parts, Narrowed(read, mask, signBit), value, most) ? builder : null;

        if (DigitRoutineIndex is null) return null;

        var narrowed = mask == -1
            ? value
            : Graph.Add(new ENode(ENodeOp.And, [value, EmitConst(Value.I64(mask))]));

        if (signBit == 0)
        {
            parts.Add(BuilderPart.Number(narrowed, most, false));

            return builder;
        }

        if (SignedDigitRoutineIndex is null) return null;

        // The high bits of a narrow signed number are meaningless. It is sign-extended by an XOR with the sign bit and
        // a subtraction of that bit.
        var extended = mask == -1
            ? narrowed
            : Graph.Add(new ENode(ENodeOp.Sub,
            [
                Graph.Add(new ENode(ENodeOp.Xor, [narrowed, EmitConst(Value.I64(signBit))])),
                EmitConst(Value.I64(signBit))
            ]));

        parts.Add(BuilderPart.Number(extended, most, true));

        return builder;
    }

    private static (ulong Magnitude, bool Negative) Narrowed(long read, long mask, long signBit)
    {
        var bits = unchecked((ulong)read & (ulong)mask);
        if (signBit == 0) return (bits, false);

        var value = unchecked((long)(bits ^ (ulong)signBit) - signBit);

        return value < 0
            ? (unchecked(~(ulong)value + 1), true)
            : ((ulong)value, false);
    }

    private bool AddNumberParts(
        List<BuilderPart> parts, (ulong Magnitude, bool Negative) number, EClassId value, int most)
    {
        if (number.Negative)
        {
            if (SignedDigitRoutineIndex is null) return false;
            parts.Add(BuilderPart.Number(value, most, true));

            return true;
        }

        parts.Add(BuilderPart.Resolved(number.Magnitude
            .ToString(CultureInfo.InvariantCulture).ToCharArray()));

        return true;
    }

    internal EClassId? AppendLiteral(EClassId builder, EClassId text)
    {
        if (!_builders.TryGetValue(builder, out var parts)) return null;
        if (!LiteralRuns.TryGetValue(text, out var run)) return null;
        if (!_literalLengthOf.TryGetValue(run, out var length)) return null;

        parts.Add(BuilderPart.Literal(run, length));

        return builder;
    }

    internal EClassId? BuildText(EClassId builder)
    {
        if (!_builders.TryGetValue(builder, out var parts)) return null;

        var capacity = 0;
        foreach (var part in parts) capacity += part.Most;

        var run = EmitNewArr(EmitConst(Value.I64(capacity)), 1, CollectedHeap.NoReferences);

        // The position of the next cell is a constant until a part takes fewer cells than it may. From there on only
        // the run knows it.
        var settled = 0;
        EClassId? cursor = null;

        foreach (var part in parts)
        {
            if (part.Kind != BuilderPartKind.Number)
                for (var i = 0; i < part.Most; i++)
                    EmitStoreInd(ElementAddress(run, At(cursor, settled, i)), Cell(part, i), 0);

            if (part.Kind == BuilderPartKind.Number)
            {
                // Writing a number's digits is a loop that a block lowering cannot emit. The routine returns where the
                // next part goes.
                cursor = part.Signed
                    ? EmitCall(SignedDigitRoutineIndex!.Value,
                    [
                        part.Value!.Value,
                        EmitConst(Value.I64(SignRun.ArrayOf(
                            TextLayout.SignCharactersAddress(Geometry.ConstantClassOrigin)))),
                        run,
                        At(cursor, settled, 0)
                    ])
                    : EmitCall(DigitRoutineIndex!.Value,
                        [part.Value!.Value, run, At(cursor, settled, 0)]);
                settled = 0;

                continue;
            }

            if (part.TakesAllCells)
            {
                if (cursor is { } held)
                    cursor = Graph.Add(new ENode(ENodeOp.Add,
                        [held, EmitConst(Value.I64(part.Most))]));
                else settled += part.Most;

                continue;
            }

            // Five less the boolean value. Everything resolved so far folds into the constant.
            var reached = cursor is { } sofar
                ? Graph.Add(new ENode(ENodeOp.Add,
                    [sofar, EmitConst(Value.I64(settled + BuilderPart.TruthMost))]))
                : EmitConst(Value.I64(settled + BuilderPart.TruthMost));

            cursor = Graph.Add(new ENode(ENodeOp.Sub, [reached, part.Value!.Value]));
            settled = 0;
        }

        var length = cursor ?? EmitConst(Value.I64(settled));

        var characters = Graph.Add(new ENode(ENodeOp.Add,
            [run, EmitConst(Value.I64(Geometry.ArrayElementBase))]));

        var passed = Graph.Add(new ENode(ENodeOp.Syscall,
            [characters, length, Effect], aux: Boundary.TextOut));
        Effect = passed;
        ReferenceKinds.Record(passed, ReferenceKind.Handle);

        // The length is a constant if the whole run was resolved and the final cursor otherwise.
        if (cursor is { } ended) NoteTextLength(passed, ended);
        else NoteTextLength(passed, settled);

        return passed;
    }

    private EClassId At(EClassId? cursor, int settled, int index)
    {
        if (cursor is not { } held) return EmitConst(Value.I64(settled + index));
        if (settled + index == 0) return held;

        return Graph.Add(new ENode(ENodeOp.Add, [held, EmitConst(Value.I64(settled + index))]));
    }

    private EClassId Cell(BuilderPart part, int index)
    {
        switch (part.Kind)
        {
            case BuilderPartKind.Settled:
                return EmitConst(Value.I64(part.Written![index]));

            case BuilderPartKind.Literal:
                return EmitLoadInd(EmitConst(Value.I64(part.Run + Geometry.ArrayElementBase + index)), 0);

            case BuilderPartKind.Character:
                return part.Value!.Value;

            default:
                var whenTrue = index < TrueWord.Length ? TrueWord[index] : FalseWord[index];
                var whenFalse = FalseWord[index];
                if (whenTrue == whenFalse) return EmitConst(Value.I64(whenFalse));

                var mask = Graph.Add(new ENode(ENodeOp.Sub,
                    [EmitConst(Value.I64(0)), part.Value!.Value]));
                var difference = Graph.Add(new ENode(ENodeOp.And,
                    [EmitConst(Value.I64(whenTrue ^ whenFalse)), mask]));

                return Graph.Add(new ENode(ENodeOp.Xor,
                    [EmitConst(Value.I64(whenFalse)), difference]));
        }
    }
}
