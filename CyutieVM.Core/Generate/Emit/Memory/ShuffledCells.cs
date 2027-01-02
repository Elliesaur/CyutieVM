using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;

namespace CyutieVM.Core.Generate.Emit.Memory;

/// <summary>Shuffles the indexes of every group with a key made from the number of the group.</summary>
internal sealed class ShuffledCells : CellScatter
{
    private const int FirstShift = 5;
    private const int SecondShift = 4;

    private readonly FieldDefinition _key;
    private readonly MethodDefinition _places;

    public ShuffledCells(IlTarget target, ulong seed)
        : base(target, seed)
    {
        var corlib = target.Holder.DeclaringModule!.CorLibTypeFactory;
        _key = new FieldDefinition(target.NextName(), EngineAccess.Field, corlib.UInt64);
        target.Holder.Fields.Add(_key);
        _places = new MethodDefinition(
            target.NextName(), EngineAccess.Member, MethodSignature.CreateStatic(corlib.IntPtr, [corlib.IntPtr]));
        _places.ImplAttributes |= MethodImplAttributes.AggressiveInlining;
        target.Holder.Methods.Add(_places);
        WritePlaces(corlib);
    }

    public override IEnumerable<CilInstruction> Places()
    {
        return [new CilInstruction(CilOpCodes.Call, _places)];
    }

    protected override IEnumerable<CilInstruction> Keep()
    {
        return [new CilInstruction(CilOpCodes.Stsfld, _key)];
    }

    // Multiplying by an odd number, adding and folding high bits into low ones all keep the cells of a group apart.
    private void WritePlaces(CorLibTypeFactory corlib)
    {
        var body = new CilMethodBody { InitializeLocals = true };
        _places.CilMethodBody = body;
        var key = new CilLocalVariable(corlib.UInt64);
        var cell = new CilLocalVariable(corlib.UInt64);
        body.LocalVariables.Add(key);
        body.LocalVariables.Add(cell);

        var code = body.Instructions;
        code.Add(CilOpCodes.Ldarg_0);
        code.Add(CilOpCodes.Conv_U8);
        code.Add(CilOpCodes.Ldc_I4, GroupBits);
        code.Add(CilOpCodes.Shr_Un);
        code.Add(CilOpCodes.Ldsfld, _key);
        code.Add(CilOpCodes.Add);
        code.Add(CilOpCodes.Ldc_I8, unchecked((long)(Draw("group") | 1UL)));
        code.Add(CilOpCodes.Mul);
        code.Add(CilOpCodes.Stloc, key);
        code.Add(CilOpCodes.Ldarg_0);
        code.Add(CilOpCodes.Conv_U8);
        code.Add(CilOpCodes.Stloc, cell);
        AddRound(code, key, cell, 20, 40, FirstShift);
        AddRound(code, key, cell, 30, 52, SecondShift);

        code.Add(CilOpCodes.Ldarg_0);
        code.Add(CilOpCodes.Conv_U8);
        code.Add(CilOpCodes.Ldc_I8, -1L << GroupBits);
        code.Add(CilOpCodes.And);
        code.Add(CilOpCodes.Ldloc, cell);
        code.Add(CilOpCodes.Or);
        code.Add(CilOpCodes.Conv_I);
        code.Add(CilOpCodes.Ret);
    }

    private static void AddRound(
        CilInstructionCollection code, CilLocalVariable key, CilLocalVariable cell, int factorAt, int stepAt, int shift)
    {
        code.Add(CilOpCodes.Ldloc, cell);
        code.Add(CilOpCodes.Ldloc, key);
        code.Add(CilOpCodes.Ldc_I4, factorAt);
        code.Add(CilOpCodes.Shr_Un);
        code.Add(CilOpCodes.Ldc_I8, 1L);
        code.Add(CilOpCodes.Or);
        code.Add(CilOpCodes.Mul);
        code.Add(CilOpCodes.Ldloc, key);
        code.Add(CilOpCodes.Ldc_I4, stepAt);
        code.Add(CilOpCodes.Shr_Un);
        code.Add(CilOpCodes.Add);
        code.Add(CilOpCodes.Ldc_I8, (1L << GroupBits) - 1);
        code.Add(CilOpCodes.And);
        code.Add(CilOpCodes.Stloc, cell);
        code.Add(CilOpCodes.Ldloc, cell);
        code.Add(CilOpCodes.Ldloc, cell);
        code.Add(CilOpCodes.Ldc_I4, shift);
        code.Add(CilOpCodes.Shr_Un);
        code.Add(CilOpCodes.Xor);
        code.Add(CilOpCodes.Stloc, cell);
    }
}
