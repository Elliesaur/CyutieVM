using AsmResolver;
using AsmResolver.DotNet;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Generate.Emit.Keys;

namespace CyutieVM.Core.Compile.ParserTricks.Bodies;

/// <summary>
///     Puts bytes that never run in front of calls. A library that takes the first for an instruction with an operand
///     reads past the call. When it saves the file the old token stays here and the call goes to another method.
/// </summary>
internal sealed class StaleCalls : ImageTrick
{
    /// <summary>One in this many calls gets the bytes.</summary>
    private const int OneOf = 4;

    /// <summary>
    ///     The number of bytes between the branch over them and the call. It is the length of an operand.
    /// </summary>
    private const int Skipped = 4;

    private const int BranchLength = 2;

    private const int CallLength = 1;

    private const byte Unassigned = 0x24;

    public override string Name => "stale-calls";

    public override ParserTrickLayer Layer => ParserTrickLayer.Bodies;

    public override OfferKind? Gives => OfferKind.Code;

    public override void Prepare(ModuleEditor module)
    {
        List<MethodDefinition> changed = [];
        foreach (var method in module.FindOptimized().Where(method => !module.Often.Contains(method)))
        {
            var code = method.CilMethodBody!.Instructions;
            var calls = Enumerable.Range(1, code.Count - 1)
                .Where(at => IsCall(code[at]) && CilFlow.IsPlain(code[at - 1]) && module.Random.Next(OneOf) == 0)
                .ToList();
            if (calls.Count == 0) continue;

            foreach (var at in Enumerable.Reverse(calls))
                code.InsertRange(at,
                [
                    new CilInstruction(CilOpCodes.Br_S, code[at].CreateLabel()),
                    .. Enumerable.Range(0, Skipped).Select(_ => new CilInstruction(CilOpCodes.Nop))
                ]);

            JumpShape.Widen(code);
            changed.Add(method);
        }

        module.Note(changed);
        module.Describe(changed);
    }

    public override void Apply(ImageEditor image)
    {
        foreach (var (row, _, code) in image.ReadBodies())
        {
            if (!image.Noted.Contains(row)) continue;

            var instructions = new CilDisassembler(code.CreateReader()).ReadInstructions();
            for (var at = 0; at + Skipped < instructions.Count; at++)
            {
                var skipped = instructions[at].Offset + BranchLength;
                if (instructions[at].OpCode.Code is CilCode.Br_S
                    && Enumerable.Range(1, Skipped).All(next => instructions[at + next].OpCode.Code is CilCode.Nop)
                    && IsHarmless(code.Data.AsSpan(skipped + Skipped + CallLength, sizeof(int))))
                    code.Data[skipped] = Unassigned;
            }

            image.OfferCode(row);
        }
    }

    // The library reads the bytes of the call's token as instructions. None of them may take an operand.
    private static bool IsHarmless(ReadOnlySpan<byte> token)
    {
        foreach (var one in token)
            if (one == Unassigned || CilOpCodes.SingleByteOpCodes[one] is not
                    { Mnemonic: not null, OperandType: CilOperandType.InlineNone })
                return false;

        return true;
    }

    private static bool IsCall(CilInstruction instruction)
    {
        return instruction.OpCode.Code is CilCode.Call or CilCode.Callvirt or CilCode.Newobj;
    }
}
