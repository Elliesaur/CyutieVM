using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Compile.Shaping.Engine;

namespace CyutieVM.Core.Generate.Emit.Keys;

/// <summary>
///     Drops the numbers an engine keeps of its readings when the program waits or shows something and when they were
///     kept for long. What was read or looked at once is then read again.
/// </summary>
internal sealed class KeptNumbers
{
    /// <summary>
    ///     The least number of milliseconds between two drops while the program rests and while it works.
    /// </summary>
    private const long LeastAtRest = 250;
    private const long LeastAtWork = 4000;

    /// <summary>The part of the run that passes between two drops at least.</summary>
    private const long PartAtRest = 8;
    private const long PartAtWork = 4;

    private readonly FieldDefinition _first;
    private readonly FieldDefinition _last;
    private readonly MethodDefinition _drop;
    private readonly (MethodDefinition Before, MethodDefinition After)? _rests;

    /// <summary>Declares the method that drops the numbers. Its body is written last.</summary>
    public KeptNumbers(IlTarget target, (MethodDefinition Before, MethodDefinition After)? rests)
    {
        _rests = rests;
        var corlib = target.Holder.DeclaringModule!.CorLibTypeFactory;
        _first = ReadingFields.Known(target);
        _last = ReadingFields.Known(target);
        Blank = ReadingFields.Known(target);
        _drop = new MethodDefinition(
            target.NextName(), EngineAccess.Member,
            MethodSignature.CreateStatic(corlib.Void, [corlib.Int64, corlib.Int64]))
        {
            ImplAttributes = MethodImplAttributes.NoInlining,
            CilMethodBody = new CilMethodBody { Instructions = { CilOpCodes.Ret } }
        };
        target.Holder.Methods.Add(_drop);
    }

    /// <summary>Gets a field that nothing writes to.</summary>
    public FieldDefinition Blank { get; }

    /// <summary>
    ///     Lists the instructions that drop the numbers before the program rests and look at the compiled code once
    ///     more.
    /// </summary>
    public IEnumerable<CilInstruction> DropAtRest()
    {
        var drop = Drop(LeastAtRest, PartAtRest);

        return _rests is { } rests ? drop.Append(new CilInstruction(CilOpCodes.Call, rests.Before)) : drop;
    }

    /// <summary>
    ///     Lists the instructions that look at the compiled code before the program goes on after a rest.
    /// </summary>
    public IEnumerable<CilInstruction> LookAfterRest()
    {
        return _rests is { } rests ? [new CilInstruction(CilOpCodes.Call, rests.After)] : [];
    }

    /// <summary>Lists the instructions that drop the numbers where they were kept for long.</summary>
    public IEnumerable<CilInstruction> DropAtWork()
    {
        return Drop(LeastAtWork, PartAtWork);
    }

    /// <summary>Writes the method. Call it after every reading is chosen.</summary>
    public void Write(IEnumerable<FieldDefinition> kept)
    {
        var module = _drop.DeclaringModule!;
        var body = new CilMethodBody { InitializeLocals = true };
        _drop.CilMethodBody = body;
        var now = new CilLocalVariable(module.CorLibTypeFactory.Int64);
        body.LocalVariables.Add(now);

        var il = body.Instructions;
        var starts = new CilInstruction(CilOpCodes.Ldloc, now);
        var done = new CilInstruction(CilOpCodes.Ret);
        il.Add(CilOpCodes.Call, module.DefaultImporter.ImportMethod(
            typeof(Environment).GetProperty(nameof(Environment.TickCount64))!.GetMethod!));
        il.Add(CilOpCodes.Stloc, now);
        il.Add(CilOpCodes.Ldsfld, _first);
        il.Add(CilOpCodes.Brtrue, new CilInstructionLabel(starts));
        il.Add(CilOpCodes.Ldloc, now);
        il.Add(CilOpCodes.Stsfld, _first);
        il.Add(CilOpCodes.Ldloc, now);
        il.Add(CilOpCodes.Stsfld, _last);

        il.Add(starts);
        il.Add(CilOpCodes.Ldsfld, _last);
        il.Add(CilOpCodes.Sub);
        il.Add(CilOpCodes.Ldarg, _drop.Parameters[0]);
        il.Add(CilOpCodes.Blt, new CilInstructionLabel(done));
        il.Add(CilOpCodes.Ldloc, now);
        il.Add(CilOpCodes.Ldsfld, _last);
        il.Add(CilOpCodes.Sub);
        il.Add(CilOpCodes.Ldarg, _drop.Parameters[1]);
        il.Add(CilOpCodes.Mul);
        il.Add(CilOpCodes.Ldloc, now);
        il.Add(CilOpCodes.Ldsfld, _first);
        il.Add(CilOpCodes.Sub);
        il.Add(CilOpCodes.Blt, new CilInstructionLabel(done));

        il.Add(CilOpCodes.Ldloc, now);
        il.Add(CilOpCodes.Stsfld, _last);
        foreach (var field in kept)
        {
            il.Add(CilOpCodes.Ldc_I8, 0L);
            il.Add(CilOpCodes.Stsfld, field);
        }

        il.Add(done);
        il.OptimizeMacros();
        BodyRegionWrap.Wrap(_drop);
    }

    private IEnumerable<CilInstruction> Drop(long least, long part)
    {
        return
        [
            new CilInstruction(CilOpCodes.Ldc_I8, least),
            new CilInstruction(CilOpCodes.Ldc_I8, part),
            new CilInstruction(CilOpCodes.Call, _drop)
        ];
    }
}
