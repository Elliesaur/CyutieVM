using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Crypto.Primitives;
using CyutieVM.Core.Generate.Forms;

namespace CyutieVM.Core.Generate.Emit.Memory;

/// <summary>Reads and writes the words of a block through members that hide them.</summary>
internal abstract class HiddenBlockWords
{
    private const int DrawShift = 29;

    private readonly Dictionary<FieldDefinition, MethodDefinition> _reads = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<FieldDefinition, MethodDefinition> _writes = new(ReferenceEqualityComparer.Instance);
    private readonly IReadOnlyList<FieldDefinition> _words;
    private readonly ulong _factor;
    private readonly ulong _step;

    protected HiddenBlockWords(
        IlTarget target, TypeDefinition block, IReadOnlyList<FieldDefinition> words, ulong order)
    {
        Target = target;
        Block = block;
        _words = words;
        _factor = SeededRandom.Hash(order, nameof(_factor)) | 1UL;
        _step = SeededRandom.Hash(order, nameof(_step)) | 1UL;
        Drawn = Add(Corlib.UInt64);
    }

    protected IlTarget Target { get; }

    protected TypeDefinition Block { get; }

    /// <summary>Gets the field with the number drawn last.</summary>
    protected FieldDefinition Drawn { get; }

    protected CorLibTypeFactory Corlib => Target.Holder.DeclaringModule!.CorLibTypeFactory;

    public static HiddenBlockWords Create(
        IlTarget target,
        TypeDefinition block,
        IReadOnlyList<FieldDefinition> words,
        BlockWords kept,
        ulong order)
    {
        return kept is BlockWords.Halved
            ? new HalvedBlockWords(target, block, words, order)
            : new SeatedBlockWords(target, block, words, order);
    }

    /// <summary>Returns the member that reads a word. The result is null for any other field.</summary>
    public MethodDefinition? ReadOf(FieldDefinition field)
    {
        return _reads.GetValueOrDefault(field);
    }

    /// <summary>Replaces every read and write of the words in the given members.</summary>
    public void Replace(IEnumerable<MethodDefinition> members, MethodDefinition constructor)
    {
        foreach (var field in _words)
        {
            var type = field.Signature!.FieldType;
            _reads[field] = Member(type, Block.ToTypeSignature());
            _writes[field] = Member(Corlib.Void, Block.ToTypeSignature(), type);
        }

        foreach (var member in members)
        foreach (var instruction in member.CilMethodBody!.Instructions)
        {
            if (instruction.Operand is not FieldDefinition field || !_reads.TryGetValue(field, out var read)) continue;

            instruction.Operand = instruction.OpCode.Code switch
            {
                CilCode.Ldfld => read,
                CilCode.Stfld => _writes[field],
                _ => throw new EmissionException("A word of a block is only read and written.")
            };
            instruction.OpCode = CilOpCodes.Call;
        }

        for (var at = 0; at < _words.Count; at++)
        {
            WriteRead(_reads[_words[at]].CilMethodBody!.Instructions, _words[at], at);
            WriteWrite(_writes[_words[at]].CilMethodBody!.Instructions, _words[at], at);
        }

        WriteOpening(constructor);
    }

    protected abstract void WriteRead(CilInstructionCollection code, FieldDefinition word, int number);

    protected abstract void WriteWrite(CilInstructionCollection code, FieldDefinition word, int number);

    /// <summary>Adds what a new block needs to the end of its constructor.</summary>
    protected abstract void AddOpening(CilInstructionCollection code);

    protected FieldDefinition Add(TypeSignature type)
    {
        var field = new FieldDefinition(Target.NextName(), FieldAttributes.Assembly, type);
        Block.Fields.Add(field);

        return field;
    }

    protected MethodDefinition Member(TypeSignature returned, params TypeSignature[] takes)
    {
        var member = new MethodDefinition(
            Target.NextName(), EngineAccess.Member, MethodSignature.CreateStatic(returned, takes))
        {
            CilMethodBody = new CilMethodBody { InitializeLocals = true }
        };
        member.ImplAttributes |= MethodImplAttributes.AggressiveInlining;
        Target.Holder.Methods.Add(member);

        return member;
    }

    /// <summary>Adds the drawing of the next number for the block in the first argument.</summary>
    protected void AddDraw(CilInstructionCollection code)
    {
        code.Add(CilOpCodes.Ldarg_0);
        code.Add(CilOpCodes.Ldarg_0);
        code.Add(CilOpCodes.Ldfld, Drawn);
        code.Add(CilOpCodes.Ldarg_0);
        code.Add(CilOpCodes.Ldfld, Drawn);
        code.Add(CilOpCodes.Ldc_I4, DrawShift);
        code.Add(CilOpCodes.Shr_Un);
        code.Add(CilOpCodes.Xor);
        code.Add(CilOpCodes.Ldc_I8, unchecked((long)_factor));
        code.Add(CilOpCodes.Mul);
        code.Add(CilOpCodes.Ldc_I8, unchecked((long)_step));
        code.Add(CilOpCodes.Add);
        code.Add(CilOpCodes.Stfld, Drawn);
    }

    private void WriteOpening(MethodDefinition constructor)
    {
        var body = constructor.CilMethodBody!;
        var code = body.Instructions;
        code.RemoveAt(code.Count - 1);

        // The place of the stack differs from run to run and from thread to thread.
        if (Target.RunByClr)
        {
            var anchor = new CilLocalVariable(Corlib.UInt64);
            body.LocalVariables.Add(anchor);
            code.Add(CilOpCodes.Ldarg_0);
            code.Add(CilOpCodes.Ldloca, anchor);
            code.Add(CilOpCodes.Conv_U);
            code.Add(CilOpCodes.Conv_U8);
            code.Add(CilOpCodes.Stfld, Drawn);
        }

        AddOpening(code);
        code.Add(CilOpCodes.Ret);
    }
}
