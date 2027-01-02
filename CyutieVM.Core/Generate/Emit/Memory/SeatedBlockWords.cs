using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;

namespace CyutieVM.Core.Generate.Emit.Memory;

/// <summary>Keeps the words of a block in an array. They move to other places after a number of writes.</summary>
internal sealed class SeatedBlockWords : HiddenBlockWords
{
    private const int FewestSeats = 32;
    private const int StepShift = 32;
    private const int CountShift = 20;

    /// <summary>The fewest writes between two moves. It is a power of two.</summary>
    private const int FewestWrites = 32;

    private readonly FieldDefinition _seats;
    private readonly FieldDefinition _spare;
    private readonly FieldDefinition _start;
    private readonly FieldDefinition _step;
    private readonly FieldDefinition _left;
    private readonly MethodDefinition _moves;
    private readonly int _count;

    public SeatedBlockWords(IlTarget target, TypeDefinition block, IReadOnlyList<FieldDefinition> words, ulong order)
        : base(target, block, words, order)
    {
        _count = FewestSeats;
        while (_count < words.Count) _count <<= 1;

        _seats = Add(Corlib.UInt64.MakeSzArrayType());
        _spare = Add(Corlib.UInt64.MakeSzArrayType());
        _start = Add(Corlib.Int32);
        _step = Add(Corlib.Int32);
        _left = Add(Corlib.Int32);
        _moves = Member(Corlib.Void, block.ToTypeSignature());
        _moves.ImplAttributes &= ~MethodImplAttributes.AggressiveInlining;
        WriteMove(_moves.CilMethodBody!);
        foreach (var word in words) block.Fields.Remove(word);
    }

    protected override void WriteRead(CilInstructionCollection code, FieldDefinition word, int number)
    {
        AddSeat(code, number);
        code.Add(CilOpCodes.Ldelem_I8);
        code.Add(CilOpCodes.Ret);
    }

    protected override void WriteWrite(CilInstructionCollection code, FieldDefinition word, int number)
    {
        var stays = new CilInstructionLabel();
        code.Add(CilOpCodes.Ldarg_0);
        code.Add(CilOpCodes.Ldarg_0);
        code.Add(CilOpCodes.Ldfld, _left);
        code.Add(CilOpCodes.Ldc_I4_1);
        code.Add(CilOpCodes.Sub);
        code.Add(CilOpCodes.Stfld, _left);
        code.Add(CilOpCodes.Ldarg_0);
        code.Add(CilOpCodes.Ldfld, _left);
        code.Add(CilOpCodes.Ldc_I4_0);
        code.Add(CilOpCodes.Bge, stays);
        code.Add(CilOpCodes.Ldarg_0);
        code.Add(CilOpCodes.Call, _moves);
        stays.Instruction = code.Add(CilOpCodes.Nop);
        AddSeat(code, number);
        code.Add(CilOpCodes.Ldarg_1);
        code.Add(CilOpCodes.Stelem_I8);
        code.Add(CilOpCodes.Ret);
    }

    protected override void AddOpening(CilInstructionCollection code)
    {
        foreach (var array in new[] { _seats, _spare })
        {
            code.Add(CilOpCodes.Ldarg_0);
            code.Add(CilOpCodes.Ldc_I4, _count);
            code.Add(CilOpCodes.Newarr, Corlib.UInt64.ToTypeDefOrRef());
            code.Add(CilOpCodes.Stfld, array);
        }

        code.Add(CilOpCodes.Ldarg_0);
        code.Add(CilOpCodes.Call, _moves);
    }

    // An odd step reaches every seat exactly once because their number is a power of two.
    private void WriteMove(CilMethodBody body)
    {
        var at = Local(body, Corlib.Int32);
        var start = Local(body, Corlib.Int32);
        var step = Local(body, Corlib.Int32);
        var code = body.Instructions;
        AddDraw(code);
        code.Add(CilOpCodes.Ldarg_0);
        code.Add(CilOpCodes.Ldfld, Drawn);
        code.Add(CilOpCodes.Conv_I4);
        code.Add(CilOpCodes.Stloc, start);
        code.Add(CilOpCodes.Ldarg_0);
        code.Add(CilOpCodes.Ldfld, Drawn);
        code.Add(CilOpCodes.Ldc_I4, StepShift);
        code.Add(CilOpCodes.Shr_Un);
        code.Add(CilOpCodes.Conv_I4);
        code.Add(CilOpCodes.Ldc_I4_1);
        code.Add(CilOpCodes.Or);
        code.Add(CilOpCodes.Stloc, step);

        code.Add(CilOpCodes.Ldc_I4_0);
        code.Add(CilOpCodes.Stloc, at);
        var next = code.Add(CilOpCodes.Ldarg_0);
        code.Add(CilOpCodes.Ldfld, _spare);
        code.Add(CilOpCodes.Ldloc, start);
        code.Add(CilOpCodes.Ldloc, at);
        code.Add(CilOpCodes.Ldloc, step);
        AddPlace(code);
        code.Add(CilOpCodes.Ldarg_0);
        code.Add(CilOpCodes.Ldfld, _seats);
        code.Add(CilOpCodes.Ldarg_0);
        code.Add(CilOpCodes.Ldfld, _start);
        code.Add(CilOpCodes.Ldloc, at);
        code.Add(CilOpCodes.Ldarg_0);
        code.Add(CilOpCodes.Ldfld, _step);
        AddPlace(code);
        code.Add(CilOpCodes.Ldelem_I8);
        code.Add(CilOpCodes.Stelem_I8);
        code.Add(CilOpCodes.Ldloc, at);
        code.Add(CilOpCodes.Ldc_I4_1);
        code.Add(CilOpCodes.Add);
        code.Add(CilOpCodes.Stloc, at);
        code.Add(CilOpCodes.Ldloc, at);
        code.Add(CilOpCodes.Ldc_I4, _count);
        code.Add(CilOpCodes.Blt, next.CreateLabel());

        var kept = Local(body, Corlib.UInt64.MakeSzArrayType());
        code.Add(CilOpCodes.Ldarg_0);
        code.Add(CilOpCodes.Ldfld, _seats);
        code.Add(CilOpCodes.Stloc, kept);
        code.Add(CilOpCodes.Ldarg_0);
        code.Add(CilOpCodes.Ldarg_0);
        code.Add(CilOpCodes.Ldfld, _spare);
        code.Add(CilOpCodes.Stfld, _seats);
        code.Add(CilOpCodes.Ldarg_0);
        code.Add(CilOpCodes.Ldloc, kept);
        code.Add(CilOpCodes.Stfld, _spare);
        code.Add(CilOpCodes.Ldarg_0);
        code.Add(CilOpCodes.Ldloc, start);
        code.Add(CilOpCodes.Stfld, _start);
        code.Add(CilOpCodes.Ldarg_0);
        code.Add(CilOpCodes.Ldloc, step);
        code.Add(CilOpCodes.Stfld, _step);

        code.Add(CilOpCodes.Ldarg_0);
        code.Add(CilOpCodes.Ldarg_0);
        code.Add(CilOpCodes.Ldfld, Drawn);
        code.Add(CilOpCodes.Ldc_I4, CountShift);
        code.Add(CilOpCodes.Shr_Un);
        code.Add(CilOpCodes.Conv_I4);
        code.Add(CilOpCodes.Ldc_I4, FewestWrites - 1);
        code.Add(CilOpCodes.And);
        code.Add(CilOpCodes.Ldc_I4, FewestWrites);
        code.Add(CilOpCodes.Add);
        code.Add(CilOpCodes.Stfld, _left);
        code.Add(CilOpCodes.Ret);
    }

    private void AddSeat(CilInstructionCollection code, int number)
    {
        code.Add(CilOpCodes.Ldarg_0);
        code.Add(CilOpCodes.Ldfld, _seats);
        code.Add(CilOpCodes.Ldarg_0);
        code.Add(CilOpCodes.Ldfld, _start);
        code.Add(CilOpCodes.Ldc_I4, number);
        code.Add(CilOpCodes.Ldarg_0);
        code.Add(CilOpCodes.Ldfld, _step);
        AddPlace(code);
    }

    /// <summary>Adds the place for a start, a number and a step on the stack.</summary>
    private void AddPlace(CilInstructionCollection code)
    {
        code.Add(CilOpCodes.Mul);
        code.Add(CilOpCodes.Add);
        code.Add(CilOpCodes.Ldc_I4, _count - 1);
        code.Add(CilOpCodes.And);
    }

    private static CilLocalVariable Local(CilMethodBody body, TypeSignature type)
    {
        var local = new CilLocalVariable(type);
        body.LocalVariables.Add(local);

        return local;
    }
}
