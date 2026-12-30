using System.Buffers.Binary;
using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Generate.Emit.Keys;

namespace CyutieVM.Core.Compile.ParserTricks.Bodies;

/// <summary>
///     Starts each protected region of the engine's routines inside a branch to the next instruction. The runtime
///     ignores the branch. A reader finds no instruction where the region starts and leaves the handler out.
/// </summary>
internal sealed class HiddenHandlers : ImageTrick
{
    /// <summary>The first byte of a branch that a region can start at.</summary>
    private const int Inside = 2;

    /// <summary>The most methods whose code is moved into a handler.</summary>
    private const int MostGuarded = 400;

    public override string Name => "hidden-handlers";

    public override ParserTrickLayer Layer => ParserTrickLayer.Handlers;

    public override OfferKind? Gives => OfferKind.Code;

    public override void Prepare(ModuleEditor module)
    {
        var methods = module.FindOptimized();
        var guarded = methods.Where(method => !module.Often.Contains(method) && GuardedBody.CanWrap(method)).ToArray();
        module.Random.Shuffle(guarded);
        foreach (var method in guarded.Take(MostGuarded)) GuardedBody.Wrap(method, module.Random);

        List<MethodDefinition> changed = [];
        foreach (var method in methods)
        {
            var body = method.CilMethodBody!;
            var starts = FindStarts(body);
            if (starts.Count == 0) continue;

            foreach (var start in starts) Precede(body, start);
            JumpShape.Widen(body.Instructions);
            changed.Add(method);
        }

        module.Note(changed);
        module.Describe(changed);
    }

    public override void Apply(ImageEditor image)
    {
        foreach (var (row, body, code) in image.ReadBodies())
        {
            if (!image.Noted.Contains(row) || body is not CilRawFatMethodBody { HasSections: true } fat) continue;

            var branches = JumpShape.FindIdle(code.Data);
            var sections = fat.ExtraSections.Where(section => section.IsEHTable).ToList();
            if (sections.Count(section => Move(section, branches)) > 0) image.OfferCode(row);
        }
    }

    /// <summary>
    ///     Returns the first instructions of the protected regions. An instruction that starts several regions is left
    ///     out because a jump to it may belong to any of them.
    /// </summary>
    private static IReadOnlyList<CilInstruction> FindStarts(CilMethodBody body)
    {
        body.Instructions.CalculateOffsets();
        var handlers = body.ExceptionHandlers;
        if (handlers.Any(handler => handler.TryStart is not CilInstructionLabel)) return [];

        return
        [
            .. handlers.GroupBy(handler => handler.TryStart!.Offset)
                .Where(tries => tries.Select(handler => handler.TryEnd!.Offset).Distinct().Count() == 1)
                .Select(tries => ((CilInstructionLabel)tries.First().TryStart!).Instruction!)
        ];
    }

    private static void Precede(CilMethodBody body, CilInstruction start)
    {
        var code = body.Instructions;
        code.CalculateOffsets();
        var region = body.ExceptionHandlers.First(handler => handler.TryStart!.Offset == start.Offset);
        var end = region.TryEnd!.Offset;
        var branch = new CilInstruction(CilOpCodes.Br, start.CreateLabel());
        var enters = branch.CreateLabel();

        foreach (var instruction in code)
            if (instruction.Offset < start.Offset || instruction.Offset >= end)
                JumpShape.Retarget(instruction, start, enters);

        foreach (var handler in body.ExceptionHandlers)
        {
            if (handler.TryEnd!.Offset == start.Offset) handler.TryEnd = enters;
            if (handler.HandlerStart!.Offset == start.Offset) handler.HandlerStart = enters;
            if (handler.HandlerEnd!.Offset == start.Offset) handler.HandlerEnd = enters;
        }

        code.Insert(CilFlow.IndexOf(code, start.CreateLabel()), branch);
    }

    private static bool Move(CilExtraSection section, IReadOnlySet<int> branches)
    {
        var moved = false;
        foreach (var at in ClauseShape.Places(section))
        {
            var clause = section.Data.AsSpan(at, ClauseShape.SizeOf(section));
            var start = section.IsFat
                ? BinaryPrimitives.ReadInt32LittleEndian(clause[4..])
                : BinaryPrimitives.ReadUInt16LittleEndian(clause[2..]);
            if (!branches.Contains(start - JumpShape.Length)) continue;

            const int back = JumpShape.Length - Inside;
            if (section.IsFat)
            {
                BinaryPrimitives.WriteInt32LittleEndian(clause[4..], start - back);
                BinaryPrimitives.WriteInt32LittleEndian(
                    clause[8..], BinaryPrimitives.ReadInt32LittleEndian(clause[8..]) + back);
            }
            else
            {
                // The length of a region is one byte here.
                if (clause[4] > byte.MaxValue - back) continue;

                BinaryPrimitives.WriteUInt16LittleEndian(clause[2..], (ushort)(start - back));
                clause[4] += back;
            }

            moved = true;
        }

        return moved;
    }
}
