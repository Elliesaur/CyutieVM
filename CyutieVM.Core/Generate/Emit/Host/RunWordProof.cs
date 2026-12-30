using System.Buffers.Binary;
using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Generate.Emit.Keys;

namespace CyutieVM.Core.Generate.Emit.Host;

/// <summary>
///     Keeps what follows from the random value of a run and from an address of that run. A value that somebody else
///     put in its place does not agree with it.
/// </summary>
internal sealed class RunWordProof
{
    private const string Purpose = "run-word-proof/v1";

    private readonly IlTarget _target;
    private readonly FieldDefinition _proof;
    private readonly HashForm _form;
    private readonly long _start;

    public RunWordProof(IlTarget target, KeySchedule keys)
    {
        var drawn = keys.Subkey(Purpose, sizeof(uint) + sizeof(long) + HashForm.DrawnBytes);
        _target = target;
        _form = new HashForm(
            (int)(BinaryPrimitives.ReadUInt32LittleEndian(drawn) % (uint)HashForm.Count),
            drawn.AsSpan(sizeof(uint) + sizeof(long)));
        _start = BinaryPrimitives.ReadInt64LittleEndian(drawn.AsSpan(sizeof(uint)));
        Chosen = ReadingFields.Known(target);
        _proof = ReadingFields.Known(target);
    }

    /// <summary>Gets the field that takes the first value a thread draws.</summary>
    public FieldDefinition Chosen { get; }

    public MethodDefinition? Supplies { get; set; }

    /// <summary>Lists the instructions that store what follows from the value in a local.</summary>
    public List<CilInstruction> Store(CilMethodBody body, CilLocalVariable word)
    {
        List<CilInstruction> il = [];
        var hash = Follow(il, body, word);
        il.Add(new CilInstruction(CilOpCodes.Ldloc, hash));
        il.Add(new CilInstruction(CilOpCodes.Stsfld, _proof));

        return il;
    }

    /// <summary>
    ///     Writes a method that mixes into a hash how the value of the run differs from what was drawn. The difference
    ///     is zero where nobody changed it.
    /// </summary>
    public MethodDefinition WriteCheck(HashForm form)
    {
        var supplies = Supplies ?? throw new EmissionException("Nothing supplies the value of the run.");
        var module = _target.Holder.DeclaringModule!;
        var wide = module.CorLibTypeFactory.UInt64;
        var check = new MethodDefinition(
            _target.NextName(), EngineAccess.Member, MethodSignature.CreateStatic(wide, [wide]));
        _target.Holder.Methods.Add(check);

        var body = new CilMethodBody { InitializeLocals = true };
        check.CilMethodBody = body;
        var word = new CilLocalVariable(wide);
        var mixed = new CilLocalVariable(wide);
        body.LocalVariables.Add(word);
        body.LocalVariables.Add(mixed);

        List<CilInstruction> il =
        [
            new CilInstruction(CilOpCodes.Call, supplies),
            new CilInstruction(CilOpCodes.Stloc, word),
            new CilInstruction(CilOpCodes.Ldarg_0),
            new CilInstruction(CilOpCodes.Stloc, mixed)
        ];
        var hash = Follow(il, body, word);
        il.AddRange(
        [
            new CilInstruction(CilOpCodes.Ldloc, hash),
            new CilInstruction(CilOpCodes.Ldsfld, _proof),
            new CilInstruction(CilOpCodes.Xor),
            new CilInstruction(CilOpCodes.Ldloc, word),
            new CilInstruction(CilOpCodes.Ldsfld, Chosen),
            new CilInstruction(CilOpCodes.Xor),
            new CilInstruction(CilOpCodes.Or)
        ]);
        form.Write(il, mixed, module.DefaultImporter);
        il.Add(new CilInstruction(CilOpCodes.Ldloc, mixed));
        il.Add(new CilInstruction(CilOpCodes.Ret));
        body.Instructions.AddRange(il);

        return check;
    }

    // The handle of a type is an address. Whatever one run stored is wrong in the next.
    private CilLocalVariable Follow(List<CilInstruction> il, CilMethodBody body, CilLocalVariable word)
    {
        var importer = _target.Holder.DeclaringModule!.DefaultImporter;
        var hash = new CilLocalVariable(_target.Holder.DeclaringModule.CorLibTypeFactory.UInt64);
        body.LocalVariables.Add(hash);
        il.Add(new CilInstruction(CilOpCodes.Ldc_I8, _start));
        il.Add(new CilInstruction(CilOpCodes.Stloc, hash));
        il.Add(new CilInstruction(CilOpCodes.Ldloc, word));
        _form.Write(il, hash, importer);
        il.Add(new CilInstruction(CilOpCodes.Ldtoken, _target.Holder));
        il.Add(new CilInstruction(CilOpCodes.Call, importer.ImportMethod(
            typeof(RuntimeTypeHandle).GetMethod(nameof(RuntimeTypeHandle.ToIntPtr), [typeof(RuntimeTypeHandle)])!)));
        il.Add(new CilInstruction(CilOpCodes.Conv_U8));
        _form.Write(il, hash, importer);

        return hash;
    }
}
