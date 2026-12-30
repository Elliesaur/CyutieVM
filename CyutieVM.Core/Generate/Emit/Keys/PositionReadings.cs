using System.Buffers.Binary;
using System.Diagnostics;
using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;

namespace CyutieVM.Core.Generate.Emit.Keys;

/// <summary>Reads the IL offsets that the runtime reports inside engine routines.</summary>
internal sealed class PositionReadings
{
    private const string Purpose = "position-site";

    private const int MostSteps = 12;

    private readonly IlTarget _target;
    private readonly KeySchedule _keys;
    private readonly CallForms _calls;
    private readonly List<PositionSite> _sites = [];

    public PositionReadings(IlTarget target, KeySchedule keys, CallForms calls)
    {
        _target = target;
        _keys = keys;
        _calls = calls;
    }

    public IReadOnlyList<PositionSite> Sites => _sites;

    public PositionSite AddThrown()
    {
        return Add(WriteThrown);
    }

    public PositionSite AddFramed()
    {
        var site = Add(WriteFramed);

        // The runtime keeps the offset of every statement only of a routine it does not optimize.
        site.Routine.ImplAttributes |= MethodImplAttributes.NoOptimization;

        return site;
    }

    /// <summary>Writes the record of every site. No body may change after this.</summary>
    public void Fill(Func<FieldDefinition, byte[]> data)
    {
        foreach (var site in _sites)
            BinaryPrimitives.WriteUInt64LittleEndian(data(site.Record), site.Correct());
    }

    private PositionSite Add(Func<CilMethodBody, CilLocalVariable, CilInstruction, CilInstruction> write)
    {
        var drawn = _keys.Subkey($"{Purpose}/{_sites.Count}/v1", FactSite.DrawnBytes);
        var (routine, measured) = Declare(drawn[0] % MostSteps, write);
        _calls.Rewrite(
            routine.CilMethodBody!, routine.CilMethodBody!.Instructions, FactSite.FormOf(drawn));
        var site = new PositionSite(ReadingFields.Record(_target), ReadingFields.Known(_target), drawn)
        {
            Routine = routine,
            Measured = measured
        };
        _sites.Add(site);

        return site;
    }

    // The steps before the measured statement move it by a drawn distance.
    private (MethodDefinition Routine, CilInstruction Measured) Declare(
        int steps, Func<CilMethodBody, CilLocalVariable, CilInstruction, CilInstruction> write)
    {
        var owner = _target.Holder;
        var module = owner.DeclaringModule!;
        var offset = new CilLocalVariable(module.CorLibTypeFactory.Int32);
        var body = new CilMethodBody { InitializeLocals = true };
        body.LocalVariables.Add(offset);

        var il = body.Instructions;
        var start = il.Add(CilOpCodes.Nop);
        for (var step = 0; step < steps; step++)
        {
            il.Add(CilOpCodes.Ldc_I4, step);
            il.Add(CilOpCodes.Stloc, offset);
        }

        var method = new MethodDefinition(
            _target.NextName(), EngineAccess.Member, MethodSignature.CreateStatic(module.CorLibTypeFactory.Int32))
        {
            ImplAttributes = MethodImplAttributes.NoInlining,
            CilMethodBody = body
        };
        owner.Methods.Add(method);

        return (method, write(body, offset, start));
    }

    private static CilInstruction WriteThrown(CilMethodBody body, CilLocalVariable offset, CilInstruction start)
    {
        var importer = body.Owner!.DeclaringModule!.DefaultImporter;
        var il = body.Instructions;
        var raises = il.Add(CilOpCodes.Ldnull);
        il.Add(CilOpCodes.Throw);
        var caught = il.Add(CilOpCodes.Newobj, importer.ImportMethod(
            typeof(StackTrace).GetConstructor([typeof(Exception)])!));
        il.Add(CilOpCodes.Ldc_I4_0);
        il.Add(CilOpCodes.Callvirt, importer.ImportMethod(
            typeof(StackTrace).GetMethod(nameof(StackTrace.GetFrame), [typeof(int)])!));
        il.Add(CilOpCodes.Callvirt, importer.ImportMethod(
            typeof(StackFrame).GetMethod(nameof(StackFrame.GetILOffset))!));
        il.Add(CilOpCodes.Stloc, offset);
        var end = new CilInstruction(CilOpCodes.Ldloc, offset);
        il.Add(CilOpCodes.Leave, new CilInstructionLabel(end));
        il.Add(end);
        il.Add(CilOpCodes.Ret);
        body.ExceptionHandlers.Add(new CilExceptionHandler
        {
            HandlerType = CilExceptionHandlerType.Exception,
            ExceptionType = importer.ImportType(typeof(NullReferenceException)),
            TryStart = new CilInstructionLabel(start),
            TryEnd = new CilInstructionLabel(caught),
            HandlerStart = new CilInstructionLabel(caught),
            HandlerEnd = new CilInstructionLabel(end)
        });

        return raises;
    }

    private static CilInstruction WriteFramed(CilMethodBody body, CilLocalVariable offset, CilInstruction start)
    {
        var importer = body.Owner!.DeclaringModule!.DefaultImporter;
        var frame = new CilLocalVariable(importer.ImportTypeSignature(typeof(StackFrame)));
        body.LocalVariables.Add(frame);

        var il = body.Instructions;
        var asks = il.Add(CilOpCodes.Ldc_I4_0);
        il.Add(CilOpCodes.Ldc_I4_0);
        il.Add(CilOpCodes.Newobj, importer.ImportMethod(
            typeof(StackFrame).GetConstructor([typeof(int), typeof(bool)])!));
        il.Add(CilOpCodes.Stloc, frame);
        il.Add(CilOpCodes.Ldloc, frame);
        il.Add(CilOpCodes.Callvirt, importer.ImportMethod(
            typeof(StackFrame).GetMethod(nameof(StackFrame.GetILOffset))!));
        il.Add(CilOpCodes.Ret);

        return asks;
    }
}
