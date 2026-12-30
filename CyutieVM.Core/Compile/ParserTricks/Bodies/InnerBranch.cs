using System.Buffers.Binary;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Generate.Emit.Keys;

namespace CyutieVM.Core.Compile.ParserTricks.Bodies;

/// <summary>
///     Starts methods with a branch into the operand of another branch. The runtime reads the zeros there as
///     instructions that do nothing. A reader has no instruction to point the first branch at.
/// </summary>
internal sealed class InnerBranch : ImageTrick
{
    /// <summary>One is enough to stop a library that saves the file. A decompiler states an error for each.</summary>
    private const int Most = 8;

    private const int Operand = 1;

    /// <summary>The bytes of the second branch that the first can jump to.</summary>
    private static readonly int[] Places = [2, 3, 4];

    public override string Name => "inner-branch";

    public override ParserTrickLayer Layer => ParserTrickLayer.Bodies;

    public override OfferKind? Gives => OfferKind.Code;

    public override void Prepare(ModuleEditor module)
    {
        var found = module.FindOptimized().Where(method => !module.Often.Contains(method)).ToArray();
        module.Random.Shuffle(found);
        var changed = found.Take(Most).ToList();
        foreach (var method in changed)
        {
            var code = method.CilMethodBody!.Instructions;
            var second = new CilInstruction(CilOpCodes.Br, code[0].CreateLabel());
            code.InsertRange(0, [new CilInstruction(CilOpCodes.Br, second.CreateLabel()), second]);
        }

        module.Note(changed);
        module.Describe(changed);
    }

    public override void Apply(ImageEditor image)
    {
        foreach (var (row, _, code) in image.ReadBodies())
        {
            if (!image.Noted.Contains(row)) continue;

            var branches = JumpShape.FindIdle(code.Data);
            if (!branches.Contains(0) || !branches.Contains(JumpShape.Length)) continue;

            BinaryPrimitives.WriteInt32LittleEndian(
                code.Data.AsSpan(Operand), Places[image.Random.Next(Places.Length)]);
            image.OfferCode(row);
        }
    }
}
