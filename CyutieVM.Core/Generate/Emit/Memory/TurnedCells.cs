using AsmResolver.DotNet;
using AsmResolver.PE.DotNet.Cil;

namespace CyutieVM.Core.Generate.Emit.Memory;

/// <summary>Flips the same bits of every index.</summary>
internal sealed class TurnedCells : CellScatter
{
    private readonly FieldDefinition _turn;

    public TurnedCells(IlTarget target, ulong seed)
        : base(target, seed)
    {
        _turn = new FieldDefinition(
            target.NextName(), EngineAccess.Field, target.Holder.DeclaringModule!.CorLibTypeFactory.Int32);
        target.Holder.Fields.Add(_turn);
    }

    public override IEnumerable<CilInstruction> Places()
    {
        return [new CilInstruction(CilOpCodes.Ldsfld, _turn), new CilInstruction(CilOpCodes.Xor)];
    }

    protected override IEnumerable<CilInstruction> Keep()
    {
        return
        [
            new CilInstruction(CilOpCodes.Ldc_I4, WordBits - GroupBits),
            new CilInstruction(CilOpCodes.Shr_Un),
            new CilInstruction(CilOpCodes.Conv_I4),
            new CilInstruction(CilOpCodes.Stsfld, _turn)
        ];
    }
}
