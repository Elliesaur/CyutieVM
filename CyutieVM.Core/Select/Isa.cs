using CyutieVM.Core.EGraph;
using CyutieVM.Core.Vm;

namespace CyutieVM.Core.Select;

/// <summary>The only writer of instructions in the machine's own set.</summary>
internal static class Isa
{
    /// <summary>Gets the IR operation that each instruction computes.</summary>
    public static IReadOnlyDictionary<Opcode, ENodeOp> Computes { get; } = new Dictionary<Opcode, ENodeOp>
    {
        [Opcode.Add] = ENodeOp.Add,
        [Opcode.And] = ENodeOp.And,
        [Opcode.Not] = ENodeOp.Not,
        [Opcode.LeftShift] = ENodeOp.Shl,
        [Opcode.RightShift] = ENodeOp.Shr
    };

    /// <summary>The name a set is searched by to find its own overwrite.</summary>
    public const string Overwrite = "move";

    public static Opcode Overwriting => Opcode.Move;

    /// <summary>The name a set is searched by to find its own complement of another operand.</summary>
    public const string Complementing = "complement";

    public static Opcode Complemented => Opcode.Complement;

    /// <summary>
    ///     Gets the operations a level depends on. A build that reaches a level picks sets that provide them.
    /// </summary>
    public static IReadOnlyList<string> RequiredOperations { get; } = [Overwrite, "or", "xor", "multiply"];

    /// <summary>Gets the operations a set may provide beyond this machine's own.</summary>
    public static IReadOnlyDictionary<Opcode, ENodeOp> ExtraOperations { get; } = new Dictionary<Opcode, ENodeOp>
    {
        [Opcode.Or] = ENodeOp.Or,
        [Opcode.Xor] = ENodeOp.Xor,
        [Opcode.Multiply] = ENodeOp.Mul,
        [Opcode.DivideUnsigned] = ENodeOp.DivUn,
        [Opcode.RemainderUnsigned] = ENodeOp.RemUn,
        [Opcode.Divide] = ENodeOp.Div,
        [Opcode.Remainder] = ENodeOp.Rem
    };

    /// <summary>Gets which outcomes each jump this writer builds transfers on.</summary>
    public static IReadOnlyDictionary<Opcode, BranchSense> Transfers { get; } = new Dictionary<Opcode, BranchSense>
    {
        [Opcode.JumpLessThan] = BranchSense.Less,
        [Opcode.JumpLessThanEqual] = BranchSense.LessOrEqual
    };

    /// <summary>Gets by sense the jumps that a set may provide and this machine lacks.</summary>
    public static IReadOnlyDictionary<BranchSense, Opcode> Transferable { get; } =
        new Dictionary<BranchSense, Opcode>
        {
            [BranchSense.Equal] = Opcode.JumpEqual,
            [BranchSense.NotEqual] = Opcode.JumpNotEqual,
            [BranchSense.Greater] = Opcode.JumpGreater,
            [BranchSense.GreaterOrEqual] = Opcode.JumpGreaterOrEqual
        };

    public static Opcode HostCall => Opcode.Syscall;

    public static IReadOnlyList<BranchSense> JumpSenses { get; } =
        [BranchSense.Less, BranchSense.LessOrEqual];

    public static Instruction Add(Operand dst, Operand src)
    {
        return new Instruction(Opcode.Add, dst, src);
    }

    public static Instruction And(Operand dst, Operand src)
    {
        return new Instruction(Opcode.And, dst, src);
    }

    public static Instruction? Or(Sets.SetEncoder? spelling, Operand dst, Operand src)
    {
        return spelling is not null && spelling.CanEncode(Opcode.Or)
            ? new Instruction(Opcode.Or, dst, src)
            : null;
    }

    public static Instruction? Move(Sets.SetEncoder? spelling, Operand dst, Operand src)
    {
        return spelling?.CanEncode(Opcode.Move) ?? true
            ? new Instruction(Opcode.Move, dst, src)
            : null;
    }

    public static Instruction? Complement(Sets.SetEncoder? spelling, Operand dst, Operand src)
    {
        return spelling?.CanEncode(Opcode.Complement) ?? true
            ? new Instruction(Opcode.Complement, dst, src)
            : null;
    }

    public static Instruction? Negate(Sets.SetEncoder? spelling, Operand dst, Operand src)
    {
        return spelling?.CanEncode(Opcode.Negate) ?? true
            ? new Instruction(Opcode.Negate, dst, src)
            : null;
    }

    public static Instruction? Xor(Sets.SetEncoder? spelling, Operand dst, Operand src)
    {
        return spelling is not null && spelling.CanEncode(Opcode.Xor)
            ? new Instruction(Opcode.Xor, dst, src)
            : null;
    }

    public static Instruction? Clearing(Sets.SetEncoder? spelling, Operand dst)
    {
        return Xor(spelling, dst, dst);
    }

    public static Instruction? Multiply(Sets.SetEncoder? spelling, Operand dst, Operand src)
    {
        return spelling is not null && spelling.CanEncode(Opcode.Multiply)
            ? new Instruction(Opcode.Multiply, dst, src)
            : null;
    }

    public static Instruction? DivideUnsigned(Sets.SetEncoder? spelling, Operand dst, Operand src)
    {
        return Dividing(Opcode.DivideUnsigned, spelling, dst, src);
    }

    public static Instruction? RemainderUnsigned(Sets.SetEncoder? spelling, Operand dst, Operand src)
    {
        return Dividing(Opcode.RemainderUnsigned, spelling, dst, src);
    }

    public static Instruction? Divide(Sets.SetEncoder? spelling, Operand dst, Operand src)
    {
        return Dividing(Opcode.Divide, spelling, dst, src);
    }

    public static Instruction? Remainder(Sets.SetEncoder? spelling, Operand dst, Operand src)
    {
        return Dividing(Opcode.Remainder, spelling, dst, src);
    }

    private static Instruction? Dividing(
        Opcode idiom, Sets.SetEncoder? spelling, Operand dst, Operand src)
    {
        return spelling is not null && spelling.CanEncode(idiom)
            ? new Instruction(idiom, dst, src)
            : null;
    }

    public static bool ClearsAgainstZero(Instruction one, byte zero, out byte register)
    {
        register = 0;
        if (one.Op != Opcode.And || !one.HasSrc) return false;
        if (one.Dst.Kind != OperandKind.Register || one.Dst.IsIndirect) return false;
        if (one.Src.Kind != OperandKind.Register || one.Src.Register != zero) return false;

        register = one.Dst.Register;

        return true;
    }

    public static bool OverwritesWhole(Instruction one, byte register, byte zero)
    {
        if (one.Dst.Kind != OperandKind.Register || one.Dst.IsIndirect) return false;
        if (one.Dst.Register != register) return false;

        return one.Op == Opcode.Move || ClearsAgainstZero(one, zero, out _);
    }

    public static int? TargetOf(Instruction one)
    {
        if (one.Dst.Kind == OperandKind.Target && !one.Dst.IsIndirect) return one.Dst.Offset;
        if (one.HasSrc && one.Src.Kind == OperandKind.Target && !one.Src.IsIndirect) return one.Src.Offset;

        return null;
    }

    public static Instruction Retargeted(Instruction one, int address)
    {
        if (one.Dst.Kind == OperandKind.Target && !one.Dst.IsIndirect)
            return one.HasSrc
                ? new Instruction(one.Op, Operand.TargetAddr(address), one.Src)
                : new Instruction(one.Op, Operand.TargetAddr(address));

        if (one.HasSrc && one.Src.Kind == OperandKind.Target && !one.Src.IsIndirect)
            return new Instruction(one.Op, one.Dst, Operand.TargetAddr(address));

        return one;
    }

    public static Instruction Clear(Operand dst, Operand zero)
    {
        return new Instruction(Opcode.And, dst, zero);
    }

    public static Instruction Not(Operand target)
    {
        return new Instruction(Opcode.Not, target);
    }

    public static Instruction ShiftLeft(Operand dst, Operand amount)
    {
        return new Instruction(Opcode.LeftShift, dst, amount);
    }

    /// <summary>Writes a logical right shift.</summary>
    public static Instruction ShiftRight(Operand dst, Operand amount)
    {
        return new Instruction(Opcode.RightShift, dst, amount);
    }

    public static Instruction Jump(BranchSense sense, Operand target)
    {
        return new Instruction(OpcodeOf(sense), target);
    }

    public static Instruction? Jump(Sets.SetEncoder? spelling, BranchSense sense, Operand target)
    {
        return spelling is not null
               && Transferable.TryGetValue(sense, out var idiom)
               && spelling.CanEncode(idiom)
            ? new Instruction(idiom, target)
            : null;
    }

    public static BranchSense? SenseOf(Instruction written)
    {
        return written.Op switch
        {
            Opcode.JumpLessThan => BranchSense.Less,
            Opcode.JumpLessThanEqual => BranchSense.LessOrEqual,
            _ => null
        };
    }

    public static bool IsFlagSetter(Instruction written)
    {
        return written.Op == Opcode.Add;
    }

    private static Opcode OpcodeOf(BranchSense sense)
    {
        return sense switch
        {
            BranchSense.Less => Opcode.JumpLessThan,
            BranchSense.LessOrEqual => Opcode.JumpLessThanEqual,
            _ => throw new NotSupportedException(
                $"This machine has no jump taken on {BranchSenses.NameOf(sense)}. An encoding that requests one is "
                + "reading a set this backend does not have.")
        };
    }

    public static Instruction Syscall(Operand index)
    {
        return new Instruction(Opcode.Syscall, index);
    }

    public static Instruction Syscall(Operand index, Operand arguments)
    {
        return new Instruction(Opcode.Syscall, index, arguments);
    }

    public static Instruction Retarget(Instruction written, Operand target)
    {
        return new Instruction(written.Op, target);
    }
    public static Instruction Rewrite(Instruction written, Operand source)
    {
        return new Instruction(written.Op, written.Dst, source);
    }

    public static Instruction Under(Opcode chosen, Instruction written, bool pairing = false)
    {
        if (written.HasSrc) return new Instruction(chosen, written.Dst, written.Src);

        return pairing
            ? new Instruction(chosen, written.Dst, written.Dst)
            : new Instruction(chosen, written.Dst);
    }
}
