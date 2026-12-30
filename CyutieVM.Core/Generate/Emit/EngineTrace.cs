using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Generate.Emit;

/// <summary>Names the entry through which the drive reports where an engine's control went.</summary>
internal static class EngineTrace
{
    public const string Named = "engine-trace";

    /// <summary>The host enters a program. The value names the program.</summary>
    public const long Entering = 1;

    /// <summary>The entry has recovered the seed.</summary>
    public const long Recovery = 2;

    /// <summary>The entry has opened every location a form keeps a value in.</summary>
    public const long Opening = 3;

    /// <summary>The entry has written the material the chosen Program form's reader reads.</summary>
    public const long KeyBytes = 4;

    /// <summary>The entry has written every receiver a fault is walked to.</summary>
    public const long Receivers = 5;

    /// <summary>The entry has written the position where control begins.</summary>
    public const long Start = 6;

    /// <summary>The entry has let control into the activation the host entered.</summary>
    public const long Entry = 7;

    /// <summary>The walk of the entered program has returned.</summary>
    public const long WalkEnd = 8;

    /// <summary>The fault that no receiver took has left the machine.</summary>
    public const long Leave = 9;

    /// <summary>The entry returns. The value is what the activation returned.</summary>
    public const long Return = 10;

    /// <summary>One program's walk begins. The value names the program.</summary>
    public const long Walking = 20;

    /// <summary>A walk reads the position control is at. The value is that position.</summary>
    public const long Position = 21;

    /// <summary>A routine at a position returned. The value is its result.</summary>
    public const long RoutineResult = 22;

    /// <summary>A walk reaches a position that no routine of the program is at. The value is that position.</summary>
    public const long Nowhere = 23;

    /// <summary>One operation of a program runs. The value is what <see cref="Current" /> packs.</summary>
    public const long Operation = 30;

    /// <summary>A raise takes a fault. The value is the name the program gave it.</summary>
    public const long Raises = 31;

    /// <summary>A walk of the regions reads whether a fault is in flight. The value is the result.</summary>
    public const long Unwinding = 32;

    /// <summary>A distinction is requested. The value is the first value it reads.</summary>
    public const long Distinguishing = 33;

    /// <summary>A distinction returned. The value is its result.</summary>
    public const long Distinguished = 34;

    /// <summary>A read completed. The value is the content of the location.</summary>
    public const long ReadCompleted = 35;

    private const int PositionAt = 8;

    private const int ProgramAt = 32;

    public static ApiMethod Shaped { get; } =
        new(Named, true, null, [WordMasks.Word, WordMasks.Word]);

    /// <summary>Packs which operation of which program is running into the single value of a report.</summary>
    public static long Current(int program, int position, MeaningEffect effect)
    {
        return ((long)program << ProgramAt) | ((long)position << PositionAt) | (byte)effect;
    }

    public static ApiMethod? Declare(IEngineTarget target, bool traces)
    {
        return traces
            ? target.DeclareHostCall(Named, Shaped.Result, Shaped.Parameters)
            : null;
    }

    public static void SupplyTo(IlTarget target, bool traces)
    {
        if (!traces) return;

        var module = target.Holder.DeclaringModule
            ?? throw new EmissionException("This target's holder belongs to no module.");

        var corlib = module.CorLibTypeFactory;
        var written = new FieldDefinition(
            target.NextName(), EngineAccess.Field, corlib.Int32);

        target.Holder.Fields.Add(written);

        var side = new MethodDefinition(
            target.NextName(),
            EngineAccess.Member,
            MethodSignature.CreateStatic(corlib.Void, [corlib.UInt64, corlib.UInt64]));

        target.Holder.Methods.Add(side);
        Write(module, side, written);
        target.Supply(Named, side);
    }

    /// <summary>Reports one site of a body being written.</summary>
    public static void At(IEngineTarget target, ApiMethod? trace, long site, MeaningValue? word)
    {
        if (trace is null) return;

        target.Call(
            trace,
            [target.Constant(WordMasks.Word, site), word ?? target.Constant(WordMasks.Word, 0)]);
    }

    private static void Write(ModuleDefinition module, MethodDefinition side, FieldDefinition written)
    {
        var body = new CilMethodBody();
        side.CilMethodBody = body;
        var il = body.Instructions;
        var full = new CilInstructionLabel();
        var corlib = module.CorLibTypeFactory;

        il.Add(CilOpCodes.Ldsfld, written);
        il.Add(CilOpCodes.Ldc_I4, EngineInstruments.TracedLines);
        il.Add(CilOpCodes.Bge, full);
        il.Add(CilOpCodes.Ldsfld, written);
        il.Add(CilOpCodes.Ldc_I4_1);
        il.Add(CilOpCodes.Add);
        il.Add(CilOpCodes.Stsfld, written);
        il.Add(CilOpCodes.Call, Erring(module));
        il.Add(CilOpCodes.Ldstr, "cyutie trace {0} {1:X16}");
        il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Box, corlib.UInt64.Type);
        il.Add(CilOpCodes.Ldarg_1);
        il.Add(CilOpCodes.Box, corlib.UInt64.Type);
        il.Add(CilOpCodes.Callvirt, Reporting(module));

        full.Instruction = il.Add(CilOpCodes.Ret);
        il.CalculateOffsets();
        il.OptimizeMacros();
    }

    private static IMethodDescriptor Erring(ModuleDefinition module)
    {
        return module.DefaultImporter.ImportMethod(
            typeof(Console).GetProperty(nameof(Console.Error))!.GetMethod!);
    }

    private static IMethodDescriptor Reporting(ModuleDefinition module)
    {
        return module.DefaultImporter.ImportMethod(
            typeof(TextWriter).GetMethod(
                nameof(TextWriter.WriteLine), [typeof(string), typeof(object), typeof(object)])!);
    }
}
