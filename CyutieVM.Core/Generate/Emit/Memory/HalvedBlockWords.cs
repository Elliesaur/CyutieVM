using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Crypto.Primitives;

namespace CyutieVM.Core.Generate.Emit.Memory;

/// <summary>Keeps one half of each word in the block and the other in a second object.</summary>
internal sealed class HalvedBlockWords : HiddenBlockWords
{
    private readonly FieldDefinition _second;
    private readonly FieldDefinition[] _halves;
    private readonly MethodDefinition _made;

    public HalvedBlockWords(IlTarget target, TypeDefinition block, IReadOnlyList<FieldDefinition> words, ulong order)
        : base(target, block, words, order)
    {
        var type = target.Declaring(Corlib.Object.ToTypeDefOrRef());
        _second = Add(type.ToTypeSignature());
        _halves =
        [
            .. words.Select(_ => new FieldDefinition(target.NextName(), FieldAttributes.Assembly, Corlib.UInt64))
        ];

        var laid = _halves.ToArray();
        new SeededRandom(SeededRandom.Hash(order, nameof(_halves))).Shuffle<FieldDefinition>(laid);
        foreach (var half in laid) type.Fields.Add(half);

        _made = MethodDefinition.CreateConstructor(target.Holder.DeclaringModule!);
        type.Methods.Add(_made);
    }

    protected override void WriteRead(CilInstructionCollection code, FieldDefinition word, int number)
    {
        code.Add(CilOpCodes.Ldarg_0);
        code.Add(CilOpCodes.Ldfld, word);
        code.Add(CilOpCodes.Ldarg_0);
        code.Add(CilOpCodes.Ldfld, _second);
        code.Add(CilOpCodes.Ldfld, _halves[number]);
        code.Add(CilOpCodes.Xor);
        code.Add(CilOpCodes.Ret);
    }

    protected override void WriteWrite(CilInstructionCollection code, FieldDefinition word, int number)
    {
        AddDraw(code);
        code.Add(CilOpCodes.Ldarg_0);
        code.Add(CilOpCodes.Ldfld, _second);
        code.Add(CilOpCodes.Ldarg_0);
        code.Add(CilOpCodes.Ldfld, Drawn);
        code.Add(CilOpCodes.Stfld, _halves[number]);
        code.Add(CilOpCodes.Ldarg_0);
        code.Add(CilOpCodes.Ldarg_1);
        code.Add(CilOpCodes.Ldarg_0);
        code.Add(CilOpCodes.Ldfld, Drawn);
        code.Add(CilOpCodes.Xor);
        code.Add(CilOpCodes.Stfld, word);
        code.Add(CilOpCodes.Ret);
    }

    protected override void AddOpening(CilInstructionCollection code)
    {
        code.Add(CilOpCodes.Ldarg_0);
        code.Add(CilOpCodes.Newobj, _made);
        code.Add(CilOpCodes.Stfld, _second);
    }
}
