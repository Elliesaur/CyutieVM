using System.Reflection;
using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Generate.Emit.Memory;
using CyutieVM.Core.Generate.Providers.Boundary;
using CyutieVM.Core.Generate.Requirements;
using CyutieVM.Core.Values;
using CyutieVM.Core.Vm;
using CyutieVM.Core.Vm.Syscalls;

namespace CyutieVM.Core.Generate.Emit.Host;

/// <summary>Writes the callee of a service the host provides.</summary>
internal static class HostServices
{
    private const int Elements = 2;

    private const int Halves = 2;

    private const int HighHalf = 8;

    private const int Salting = 8;

    private const string NamesNoType =
        "this build's programs name none of the host's own types and the ordinal this service reads names nothing";

    /// <summary>Writes one service's callee. Returns <c>null</c> on success or why it was refused.</summary>
    public static string? Wrote(
        ModuleDefinition module, MethodDefinition side, CrossedShape service, HostCalleeAccess reach)
    {
        if (!Boundaries.IsNumbered(service.Named))
            return "no host call of this build names this service and nothing calls it";

        switch (service.Named)
        {
            case Boundaries.MakesFault:
                return WriteFault(module, side, reach.Handles);
            case Boundaries.FloatingArithmetic:
                return WriteArithmetic(module, side);
            case Boundaries.TextLength:
                return WriteLength(module, side, reach.Handles);
            case Boundaries.InitialisesOnce:
                return WriteGate(module, side, reach);
            case Boundaries.TestsType:
                return reach.Named() is { } named
                    ? WriteTypeTest(module, side, named, reach.Handles)
                    : NamesNoType;
            case Boundaries.TextOut:
                return WriteText(module, side, reach, false);
            case Boundaries.OpensText:
                return WriteText(module, side, reach, true);
            case Boundaries.BoxesValue:
                return reach.Named() is { } boxing
                    ? WriteBox(module, side, boxing, reach.Handles, reach.Values())
                    : NamesNoType;
            case Boundaries.ReadsBox:
                return reach.Named() is { } reading
                    ? WriteBoxRead(module, side, reading, reach.Handles, reach.Values())
                    : NamesNoType;
            case Boundaries.MakesArray:
                return reach.Named() is { } running
                    ? WriteRun(module, side, running, reach.Handles, reach.Values())
                    : NamesNoType;
            case Boundaries.WritesNumber:
                return WriteNumber(module, side, reach);
            case Boundaries.TextIn:
                return "no lifted program in this build uses this service and there is no definition to check its "
                       + "values against";
            case Boundaries.BindsRegion:
                return WriteSecret(module, side, held: false, reach);
            case Boundaries.BindsRegionFromText:
                return WriteSecret(module, side, held: true, reach);
            default:
                return "no body of this emission defines what this service does";
        }
    }

    private static string? WriteGate(ModuleDefinition module, MethodDefinition side, HostCalleeAccess reach)
    {
        var halves = Enum.GetValues<TypeInitializerOp>();
        for (var at = 0; at < halves.Length; at++)
            if ((int)halves[at] != at)
                return "the halves of the initialiser protocol are not a run counted from nothing";

        var claimed = reach.Claimed();
        var il = StartBody(side).Instructions;
        var importer = module.DefaultImporter;
        var ready = new CilInstructionLabel();
        var nothing = new CilInstructionLabel();

        WriteRunValue(il, reach.DrawsRunValue);
        if (reach.Isolates)
        {
            WriteHostGate(module, il, claimed, reach.InitialiserGate(), reach.AtomicGate());

            return null;
        }

        il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Ldc_I4, (int)TypeInitializerOp.Begin);
        il.Add(CilOpCodes.Conv_I8);
        il.Add(CilOpCodes.Bne_Un, nothing);
        il.Add(CilOpCodes.Ldsfld, claimed);
        il.Add(CilOpCodes.Brtrue, ready);
        il.Add(CilOpCodes.Newobj, Gathering(importer));
        il.Add(CilOpCodes.Stsfld, claimed);
        ready.Instruction = il.Add(CilOpCodes.Ldsfld, claimed);
        il.Add(CilOpCodes.Ldarg_1);
        il.Add(CilOpCodes.Callvirt, Adding(importer));
        il.Add(CilOpCodes.Conv_U8);
        il.Add(CilOpCodes.Ret);

        nothing.Instruction = il.Add(CilOpCodes.Ldc_I4_0);
        il.Add(CilOpCodes.Conv_U8);
        il.Add(CilOpCodes.Ret);
        il.OptimizeMacros();

        return null;
    }

    private static void WriteRunValue(CilInstructionCollection il, IMethodDescriptor? draws)
    {
        var other = new CilInstructionLabel();
        il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Ldc_I4, (int)TypeInitializerOp.Draw);
        il.Add(CilOpCodes.Conv_I8);
        il.Add(CilOpCodes.Bne_Un, other);
        if (draws is null)
        {
            il.Add(CilOpCodes.Ldc_I4_0);
            il.Add(CilOpCodes.Conv_U8);
        }
        else
        {
            il.Add(CilOpCodes.Call, draws);
        }

        il.Add(CilOpCodes.Ret);
        other.Instruction = il.Add(CilOpCodes.Nop);
    }

    private static void WriteHostGate(
        ModuleDefinition module,
        CilInstructionCollection il,
        FieldDefinition claimed,
        EngineSpinLock initialiser,
        EngineSpinLock atomic)
    {
        var importer = module.DefaultImporter;
        var ready = new CilInstructionLabel();
        var taken = new CilInstructionLabel();
        var finished = new CilInstructionLabel();
        var nothing = new CilInstructionLabel();
        var notTaking = new CilInstructionLabel();
        var claiming = new CilInstructionLabel();

        il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Ldc_I4, (int)TypeInitializerOp.Take);
        il.Add(CilOpCodes.Conv_I8);
        il.Add(CilOpCodes.Bne_Un, notTaking);
        il.Add(CilOpCodes.Call, atomic.Enters);
        il.Add(CilOpCodes.Br, nothing);

        notTaking.Instruction = il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Ldc_I4, (int)TypeInitializerOp.Give);
        il.Add(CilOpCodes.Conv_I8);
        il.Add(CilOpCodes.Bne_Un, claiming);
        il.Add(CilOpCodes.Call, atomic.Exits);
        il.Add(CilOpCodes.Br, nothing);

        claiming.Instruction = il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Ldc_I4, (int)TypeInitializerOp.End);
        il.Add(CilOpCodes.Conv_I8);
        il.Add(CilOpCodes.Beq, finished);
        il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Ldc_I4, (int)TypeInitializerOp.Begin);
        il.Add(CilOpCodes.Conv_I8);
        il.Add(CilOpCodes.Bne_Un, nothing);

        il.Add(CilOpCodes.Call, initialiser.Enters);
        il.Add(CilOpCodes.Ldsfld, claimed);
        il.Add(CilOpCodes.Brtrue, ready);
        il.Add(CilOpCodes.Newobj, Gathering(importer));
        il.Add(CilOpCodes.Stsfld, claimed);
        ready.Instruction = il.Add(CilOpCodes.Ldsfld, claimed);
        il.Add(CilOpCodes.Ldarg_1);
        il.Add(CilOpCodes.Callvirt, Adding(importer));
        il.Add(CilOpCodes.Brfalse, taken);
        il.Add(CilOpCodes.Ldc_I4_1);
        il.Add(CilOpCodes.Conv_U8);
        il.Add(CilOpCodes.Ret);

        taken.Instruction = il.Add(CilOpCodes.Call, initialiser.Exits);
        il.Add(CilOpCodes.Br, nothing);

        finished.Instruction = il.Add(CilOpCodes.Call, initialiser.Exits);

        nothing.Instruction = il.Add(CilOpCodes.Ldc_I4_0);
        il.Add(CilOpCodes.Conv_U8);
        il.Add(CilOpCodes.Ret);
        il.OptimizeMacros();
    }

    private static string? WriteTypeTest(
        ModuleDefinition module, MethodDefinition side, HostTypes named, HostHandles handles)
    {
        var body = StartBody(side);
        var il = body.Instructions;
        var importer = module.DefaultImporter;
        var type = new CilLocalVariable(module.DefaultImporter.ImportTypeSignature(typeof(Type)));
        body.LocalVariables.Add(type);
        var none = new CilInstructionLabel();

        il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Call, named.Names);
        il.Add(CilOpCodes.Stloc, type);
        il.Add(CilOpCodes.Ldloc, type);
        il.Add(CilOpCodes.Brfalse, none);
        il.Add(CilOpCodes.Ldloc, type);
        il.Add(CilOpCodes.Ldarg_1);
        il.Add(CilOpCodes.Call, handles.Resolves);
        il.Add(CilOpCodes.Callvirt, Instancing(importer));
        il.Add(CilOpCodes.Conv_U8);
        il.Add(CilOpCodes.Ret);
        none.Instruction = il.Add(CilOpCodes.Ldc_I4_0);
        il.Add(CilOpCodes.Conv_U8);
        il.Add(CilOpCodes.Ret);
        il.OptimizeMacros();

        return null;
    }

    private static string? WriteNumber(ModuleDefinition module, MethodDefinition side, HostCalleeAccess reach)
    {
        var body = StartBody(side);
        var il = body.Instructions;
        var importer = module.DefaultImporter;
        var value = new CilLocalVariable(module.CorLibTypeFactory.Int64);
        var written = new CilLocalVariable(module.CorLibTypeFactory.String);
        var at = new CilLocalVariable(module.CorLibTypeFactory.Int32);
        body.LocalVariables.Add(value);
        body.LocalVariables.Add(written);
        body.LocalVariables.Add(at);
        var walk = new CilInstructionLabel();
        var laid = new CilInstructionLabel();

        il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Stloc, value);
        il.Add(CilOpCodes.Ldloca, value);
        il.Add(CilOpCodes.Call, Writing(importer));
        il.Add(CilOpCodes.Stloc, written);
        il.Add(CilOpCodes.Ldc_I4_0);
        il.Add(CilOpCodes.Stloc, at);

        walk.Instruction = il.Add(CilOpCodes.Ldloc, at);
        il.Add(CilOpCodes.Ldloc, written);
        il.Add(CilOpCodes.Call, Counting(importer));
        il.Add(CilOpCodes.Bge, laid);
        il.Add(CilOpCodes.Ldc_I8, HostCalleeAccess.Memory());
        il.Add(CilOpCodes.Ldarg_2);
        il.Add(CilOpCodes.Ldc_I8, (long)MemoryMap.ArrayElementBase);
        il.Add(CilOpCodes.Add);
        il.Add(CilOpCodes.Ldarg_3);
        il.Add(CilOpCodes.Add);
        il.Add(CilOpCodes.Ldloc, at);
        il.Add(CilOpCodes.Conv_I8);
        il.Add(CilOpCodes.Add);
        il.Add(CilOpCodes.Ldloc, written);
        il.Add(CilOpCodes.Ldloc, at);
        il.Add(CilOpCodes.Call, Lettering(importer));
        il.Add(CilOpCodes.Conv_U8);
        il.Add(CilOpCodes.Call, reach.Puts());
        il.Add(CilOpCodes.Ldloc, at);
        il.Add(CilOpCodes.Ldc_I4_1);
        il.Add(CilOpCodes.Add);
        il.Add(CilOpCodes.Stloc, at);
        il.Add(CilOpCodes.Br, walk);

        laid.Instruction = il.Add(CilOpCodes.Ldarg_3);
        il.Add(CilOpCodes.Ldloc, at);
        il.Add(CilOpCodes.Conv_I8);
        il.Add(CilOpCodes.Add);
        il.Add(CilOpCodes.Ret);
        il.OptimizeMacros();

        return null;
    }

    private static string? WriteText(
        ModuleDefinition module, MethodDefinition side, HostCalleeAccess reach, bool opens)
    {
        var body = StartBody(side);
        var il = body.Instructions;
        var importer = module.DefaultImporter;
        var spelled = new CilLocalVariable(importer.ImportTypeSignature(typeof(System.Text.StringBuilder)));
        var at = new CilLocalVariable(module.CorLibTypeFactory.Int32);
        var where = new CilLocalVariable(module.CorLibTypeFactory.UInt64);
        body.LocalVariables.Add(spelled);
        body.LocalVariables.Add(at);
        body.LocalVariables.Add(where);
        var walk = new CilInstructionLabel();
        var made = new CilInstructionLabel();

        // No run this engine makes may reach the host. A level above compiles this engine again and a run made here
        // would be one of its own. Each character is passed to the builder separately.
        il.Add(CilOpCodes.Ldarg_1);
        il.Add(CilOpCodes.Conv_I4);
        il.Add(CilOpCodes.Newobj, Builder(importer));
        il.Add(CilOpCodes.Stloc, spelled);
        il.Add(CilOpCodes.Ldc_I4_0);
        il.Add(CilOpCodes.Stloc, at);

        walk.Instruction = il.Add(CilOpCodes.Ldloc, at);
        il.Add(CilOpCodes.Ldarg_1);
        il.Add(CilOpCodes.Conv_I4);
        il.Add(CilOpCodes.Bge, made);
        il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Ldloc, at);
        il.Add(CilOpCodes.Conv_I8);
        il.Add(CilOpCodes.Add);
        il.Add(CilOpCodes.Stloc, where);
        il.Add(CilOpCodes.Ldloc, spelled);
        reach.WritePositionMeaning(body, where);
        if (opens) SealedTexts.WriteNext(body, side.Parameters[2], reach.Seed);
        il.Add(CilOpCodes.Conv_U2);
        il.Add(CilOpCodes.Callvirt, Appending(importer));
        il.Add(CilOpCodes.Pop);
        il.Add(CilOpCodes.Ldloc, at);
        il.Add(CilOpCodes.Ldc_I4_1);
        il.Add(CilOpCodes.Add);
        il.Add(CilOpCodes.Stloc, at);
        il.Add(CilOpCodes.Br, walk);

        made.Instruction = il.Add(CilOpCodes.Ldloc, spelled);
        il.Add(CilOpCodes.Callvirt, Finished(importer));

        // Two threads that open a text at once get the same string.
        if (opens) il.Add(CilOpCodes.Call, Shared(importer));
        il.Add(CilOpCodes.Call, reach.Handles.Interns);
        il.Add(CilOpCodes.Ret);
        il.OptimizeMacros();

        return null;
    }

    private static string? WriteSecret(
        ModuleDefinition module, MethodDefinition side, bool held, HostCalleeAccess reach)
    {
        if (reach.Binds() is not { } binds)
            return "this build stages nothing and no state holds the key a candidate derives";

        if (reach.Guarded == 0)
            return "this build's secret guards no region and no part waits on what a candidate derives";

        if (reach.Guarded > reach.Stages())
            return $"this build's secret guards {reach.Guarded} regions but the chosen Readiness form stages "
                   + $"{reach.Stages()} parts. A key would be given to a part the run does not hold";

        var body = StartBody(side);
        var message = new CilLocalVariable(module.CorLibTypeFactory.Byte.MakeSzArrayType());
        body.LocalVariables.Add(message);
        var bound = new CilInstructionLabel();

        if (held) WriteHostCandidate(module, body, message, bound, reach.Handles);
        else WriteRunCandidate(module, body, message, bound, reach);

        WriteKeys(module, body, message, bound, binds, reach);
        body.Instructions.OptimizeMacros();

        return null;
    }

    private static void WriteHostCandidate(
        ModuleDefinition module,
        CilMethodBody body,
        CilLocalVariable message,
        CilInstructionLabel bound,
        HostHandles handles)
    {
        var il = body.Instructions;
        var importer = module.DefaultImporter;
        var text = new CilLocalVariable(module.CorLibTypeFactory.String);
        var characters = new CilLocalVariable(module.CorLibTypeFactory.Int32);
        var at = new CilLocalVariable(module.CorLibTypeFactory.Int32);
        var character = new CilLocalVariable(module.CorLibTypeFactory.UInt64);
        foreach (var local in new[] { text, characters, at, character }) body.LocalVariables.Add(local);
        var empty = new CilInstructionLabel();
        var counted = new CilInstructionLabel();
        var walk = new CilInstructionLabel();

        il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Call, handles.Resolves);
        il.Add(CilOpCodes.Isinst, importer.ImportType(typeof(string)));
        il.Add(CilOpCodes.Stloc, text);
        il.Add(CilOpCodes.Ldloc, text);
        il.Add(CilOpCodes.Brfalse, empty);
        il.Add(CilOpCodes.Ldloc, text);
        il.Add(CilOpCodes.Callvirt, Counting(importer));
        il.Add(CilOpCodes.Stloc, characters);
        il.Add(CilOpCodes.Br, counted);

        empty.Instruction = il.Add(CilOpCodes.Ldc_I4_0);
        il.Add(CilOpCodes.Stloc, characters);

        counted.Instruction = Opening(module, il, message, characters, at);

        walk.Instruction = il.Add(CilOpCodes.Ldloc, at);
        il.Add(CilOpCodes.Ldloc, characters);
        il.Add(CilOpCodes.Bge, bound);
        il.Add(CilOpCodes.Ldloc, text);
        il.Add(CilOpCodes.Ldloc, at);
        il.Add(CilOpCodes.Callvirt, Lettering(importer));
        Halved(il, message, at, character);
        Stepped(il, at, walk);
    }

    private static void WriteRunCandidate(
        ModuleDefinition module,
        CilMethodBody body,
        CilLocalVariable message,
        CilInstructionLabel bound,
        HostCalleeAccess reach)
    {
        var il = body.Instructions;
        var characters = new CilLocalVariable(module.CorLibTypeFactory.Int32);
        var at = new CilLocalVariable(module.CorLibTypeFactory.Int32);
        var character = new CilLocalVariable(module.CorLibTypeFactory.UInt64);
        var where = new CilLocalVariable(module.CorLibTypeFactory.UInt64);
        foreach (var local in new[] { characters, at, character, where })
            body.LocalVariables.Add(local);

        var walk = new CilInstructionLabel();

        il.Add(CilOpCodes.Ldarg_1);
        il.Add(CilOpCodes.Conv_I4);
        il.Add(CilOpCodes.Stloc, characters);
        Opening(module, il, message, characters, at);

        walk.Instruction = il.Add(CilOpCodes.Ldloc, at);
        il.Add(CilOpCodes.Ldloc, characters);
        il.Add(CilOpCodes.Bge, bound);
        il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Ldloc, at);
        il.Add(CilOpCodes.Conv_I8);
        il.Add(CilOpCodes.Add);
        il.Add(CilOpCodes.Stloc, where);
        reach.WritePositionMeaning(body, where);
        Halved(il, message, at, character);
        Stepped(il, at, walk);
    }

    private static CilInstruction Opening(
        ModuleDefinition module,
        CilInstructionCollection il,
        CilLocalVariable message,
        CilLocalVariable characters,
        CilLocalVariable at)
    {
        var opened = il.Add(CilOpCodes.Ldloc, characters);
        il.Add(CilOpCodes.Ldc_I4, Halves);
        il.Add(CilOpCodes.Mul);
        il.Add(CilOpCodes.Ldc_I4, Salting);
        il.Add(CilOpCodes.Add);
        il.Add(CilOpCodes.Newarr, module.CorLibTypeFactory.Byte.ToTypeDefOrRef());
        il.Add(CilOpCodes.Stloc, message);
        il.Add(CilOpCodes.Ldc_I4_0);
        il.Add(CilOpCodes.Stloc, at);

        return opened;
    }

    private static void Stepped(
        CilInstructionCollection il, CilLocalVariable at, CilInstructionLabel walk)
    {
        il.Add(CilOpCodes.Ldloc, at);
        il.Add(CilOpCodes.Ldc_I4_1);
        il.Add(CilOpCodes.Add);
        il.Add(CilOpCodes.Stloc, at);
        il.Add(CilOpCodes.Br, walk);
    }

    private static void Halved(
        CilInstructionCollection il,
        CilLocalVariable message,
        CilLocalVariable at,
        CilLocalVariable character)
    {
        il.Add(CilOpCodes.Conv_U8);
        il.Add(CilOpCodes.Stloc, character);

        il.Add(CilOpCodes.Ldloc, message);
        il.Add(CilOpCodes.Ldloc, at);
        il.Add(CilOpCodes.Ldc_I4, Halves);
        il.Add(CilOpCodes.Mul);
        il.Add(CilOpCodes.Ldloc, character);
        il.Add(CilOpCodes.Conv_U1);
        il.Add(CilOpCodes.Stelem_I1);

        il.Add(CilOpCodes.Ldloc, message);
        il.Add(CilOpCodes.Ldloc, at);
        il.Add(CilOpCodes.Ldc_I4, Halves);
        il.Add(CilOpCodes.Mul);
        il.Add(CilOpCodes.Ldc_I4_1);
        il.Add(CilOpCodes.Add);
        il.Add(CilOpCodes.Ldloc, character);
        il.Add(CilOpCodes.Ldc_I4, HighHalf);
        il.Add(CilOpCodes.Shr_Un);
        il.Add(CilOpCodes.Conv_U1);
        il.Add(CilOpCodes.Stelem_I1);
    }

    private static void WriteKeys(
        ModuleDefinition module,
        CilMethodBody body,
        CilLocalVariable message,
        CilInstructionLabel bound,
        MethodDefinition binds,
        HostCalleeAccess reach)
    {
        var il = body.Instructions;
        var word = new CilLocalVariable(module.CorLibTypeFactory.UInt64);
        var into = new CilLocalVariable(module.CorLibTypeFactory.Int32);
        var place = new CilLocalVariable(module.CorLibTypeFactory.Int32);
        var part = new CilLocalVariable(module.CorLibTypeFactory.Int32);
        foreach (var local in new[] { word, into, place, part }) body.LocalVariables.Add(local);
        var schedule = reach.Schedule();
        var salt = new CilInstructionLabel();
        var salted = new CilInstructionLabel();
        var give = new CilInstructionLabel();
        var given = new CilInstructionLabel();

        bound.Instruction = il.Add(CilOpCodes.Ldc_I8, schedule[0]);
        il.Add(CilOpCodes.Ldc_I8, schedule[1]);
        il.Add(CilOpCodes.Call, reach.Derives());
        il.Add(CilOpCodes.Stloc, word);
        il.Add(CilOpCodes.Ldloc, message);
        il.Add(CilOpCodes.Ldlen);
        il.Add(CilOpCodes.Conv_I4);
        il.Add(CilOpCodes.Ldc_I4, Salting);
        il.Add(CilOpCodes.Sub);
        il.Add(CilOpCodes.Stloc, into);
        il.Add(CilOpCodes.Ldc_I4_0);
        il.Add(CilOpCodes.Stloc, place);

        salt.Instruction = il.Add(CilOpCodes.Ldloc, place);
        il.Add(CilOpCodes.Ldc_I4, Salting);
        il.Add(CilOpCodes.Bge, salted);
        il.Add(CilOpCodes.Ldloc, message);
        il.Add(CilOpCodes.Ldloc, into);
        il.Add(CilOpCodes.Ldloc, place);
        il.Add(CilOpCodes.Add);
        il.Add(CilOpCodes.Ldloc, word);
        il.Add(CilOpCodes.Ldloc, place);
        il.Add(CilOpCodes.Ldc_I4, HighHalf);
        il.Add(CilOpCodes.Mul);
        il.Add(CilOpCodes.Shr_Un);
        il.Add(CilOpCodes.Conv_U1);
        il.Add(CilOpCodes.Stelem_I1);
        Stepped(il, place, salt);

        salted.Instruction = il.Add(CilOpCodes.Ldc_I4_0);
        il.Add(CilOpCodes.Stloc, part);

        give.Instruction = il.Add(CilOpCodes.Ldloc, part);
        il.Add(CilOpCodes.Ldc_I4, reach.Guarded);
        il.Add(CilOpCodes.Bge, given);
        il.Add(CilOpCodes.Ldloc, message);
        il.Add(CilOpCodes.Ldloc, part);
        il.Add(CilOpCodes.Conv_U8);
        il.Add(CilOpCodes.Call, binds);
        il.Add(CilOpCodes.Pop);
        Stepped(il, part, give);

        given.Instruction = il.Add(CilOpCodes.Nop);
        RunWriting.Clear(body, module, message);
        il.Add(CilOpCodes.Ldc_I4_0);
        il.Add(CilOpCodes.Conv_U8);
        il.Add(CilOpCodes.Ret);
    }

    private static string? WriteBox(
        ModuleDefinition module,
        MethodDefinition side,
        HostTypes named,
        HostHandles handles,
        HostValues values)
    {
        var il = CreateBody(module, side, named, out var declared, out var none).Instructions;
        il.Add(CilOpCodes.Ldarg_1);
        il.Add(CilOpCodes.Ldloc, declared);
        il.Add(CilOpCodes.Call, values.Into);
        il.Add(CilOpCodes.Call, handles.Interns);
        il.Add(CilOpCodes.Ret);
        Nothing(il, none);

        return null;
    }

    private static string? WriteBoxRead(
        ModuleDefinition module,
        MethodDefinition side,
        HostTypes named,
        HostHandles handles,
        HostValues values)
    {
        var il = CreateBody(module, side, named, out var declared, out var none).Instructions;
        il.Add(CilOpCodes.Ldarg_1);
        il.Add(CilOpCodes.Call, handles.Resolves);
        il.Add(CilOpCodes.Ldloc, declared);
        il.Add(CilOpCodes.Call, values.OutOf);
        il.Add(CilOpCodes.Ret);
        Nothing(il, none);

        return null;
    }

    private static string? WriteRun(
        ModuleDefinition module,
        MethodDefinition side,
        HostTypes named,
        HostHandles handles,
        HostValues values)
    {
        var body = CreateBody(module, side, named, out var declared, out var none);
        var il = body.Instructions;
        var made = new CilLocalVariable(module.DefaultImporter.ImportTypeSignature(typeof(Array)));
        body.LocalVariables.Add(made);

        var placed = new CilInstructionLabel();
        var importer = module.DefaultImporter;

        il.Add(CilOpCodes.Ldarg_1);
        il.Add(CilOpCodes.Ldc_I4_0);
        il.Add(CilOpCodes.Conv_I8);
        il.Add(CilOpCodes.Blt, none);
        il.Add(CilOpCodes.Ldloc, declared);
        il.Add(CilOpCodes.Ldarg_1);
        il.Add(CilOpCodes.Conv_I4);
        il.Add(CilOpCodes.Call, Running(importer));
        il.Add(CilOpCodes.Stloc, made);

        for (var at = Elements; at < side.Parameters.Count; at++)
        {
            il.Add(CilOpCodes.Ldarg_1);
            il.Add(CilOpCodes.Ldc_I8, (long)(at - Elements));
            il.Add(CilOpCodes.Ble, placed);
            il.Add(CilOpCodes.Ldloc, made);
            il.Add(CilOpCodes.Ldarg, side.Parameters[at]);
            il.Add(CilOpCodes.Ldloc, declared);
            il.Add(CilOpCodes.Call, values.Into);
            il.Add(CilOpCodes.Ldc_I4, at - Elements);
            il.Add(CilOpCodes.Callvirt, Placing(importer));
        }

        placed.Instruction = il.Add(CilOpCodes.Ldloc, made);
        il.Add(CilOpCodes.Call, handles.Interns);
        il.Add(CilOpCodes.Ret);
        Nothing(il, none);

        return null;
    }

    private static CilMethodBody CreateBody(
        ModuleDefinition module,
        MethodDefinition side,
        HostTypes named,
        out CilLocalVariable declared,
        out CilInstructionLabel none)
    {
        var body = StartBody(side);
        declared = new CilLocalVariable(module.DefaultImporter.ImportTypeSignature(typeof(Type)));
        body.LocalVariables.Add(declared);
        none = new CilInstructionLabel();

        var il = body.Instructions;
        il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Call, named.Names);
        il.Add(CilOpCodes.Stloc, declared);
        il.Add(CilOpCodes.Ldloc, declared);
        il.Add(CilOpCodes.Brfalse, none);

        return body;
    }

    private static void Nothing(CilInstructionCollection il, CilInstructionLabel none)
    {
        none.Instruction = il.Add(CilOpCodes.Ldc_I4_0);
        il.Add(CilOpCodes.Conv_I8);
        il.Add(CilOpCodes.Ret);
        il.OptimizeMacros();
    }

    private static string? WriteFault(
        ModuleDefinition module, MethodDefinition side, HostHandles handles)
    {
        Type[] faulted =
        [
            typeof(DivideByZeroException), typeof(OverflowException), typeof(NullReferenceException),
            typeof(IndexOutOfRangeException), typeof(InvalidCastException), typeof(OutOfMemoryException)
        ];

        var kinds = Enum.GetValues<SynthesizedFault>();
        if (kinds.Length != faulted.Length)
            return "the host declares a fault this emission has no object for";

        for (var at = 0; at < kinds.Length; at++)
            if ((int)kinds[at] != at)
                return "the fault kinds are not a run counted from nothing and no switch names them";

        var il = StartBody(side).Instructions;
        var importer = module.DefaultImporter;
        var arms = Arms(faulted.Length);

        il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Conv_I4);
        il.Add(CilOpCodes.Switch, Labels(arms));
        il.Add(CilOpCodes.Newobj, Constructing(importer, typeof(NotSupportedException)));
        il.Add(CilOpCodes.Throw);

        for (var at = 0; at < faulted.Length; at++)
        {
            arms[at].Instruction = il.Add(CilOpCodes.Newobj, Constructing(importer, faulted[at]));
            il.Add(CilOpCodes.Call, handles.Interns);
            il.Add(CilOpCodes.Ret);
        }

        il.OptimizeMacros();

        return null;
    }

    private static string? WriteArithmetic(ModuleDefinition module, MethodDefinition side)
    {
        var ops = Enum.GetValues<FloatOp>();
        for (var at = 0; at < ops.Length; at++)
            if ((int)ops[at] != at)
                return "the floating point operations are not a run counted from nothing";

        var il = StartBody(side).Instructions;
        var importer = module.DefaultImporter;
        var arms = Arms(ops.Length);

        il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Conv_I4);
        il.Add(CilOpCodes.Switch, Labels(arms));
        il.Add(CilOpCodes.Ldc_I4_0);
        il.Add(CilOpCodes.Conv_U8);
        il.Add(CilOpCodes.Ret);

        for (var at = 0; at < ops.Length; at++)
        {
            arms[at].Instruction = il.Add(CilOpCodes.Nop);
            if (!WroteOneOperation(il, side, importer, ops[at]))
                return $"no body of this emission implements the floating point operation {ops[at]}";

            il.Add(CilOpCodes.Ret);
        }

        il.OptimizeMacros();

        return null;
    }

    private static bool WroteOneOperation(
        CilInstructionCollection il, MethodDefinition side, ReferenceImporter importer, FloatOp op)
    {
        switch (op)
        {
            case FloatOp.Add: return Binary(il, side, importer, CilOpCodes.Add);
            case FloatOp.Sub: return Binary(il, side, importer, CilOpCodes.Sub);
            case FloatOp.Mul: return Binary(il, side, importer, CilOpCodes.Mul);
            case FloatOp.Div: return Binary(il, side, importer, CilOpCodes.Div);
            case FloatOp.Rem: return Binary(il, side, importer, CilOpCodes.Rem);
            case FloatOp.CompareEqual: return Compared(il, side, importer, CilOpCodes.Ceq);
            case FloatOp.CompareLess: return Compared(il, side, importer, CilOpCodes.Clt);
            case FloatOp.CompareGreater: return Compared(il, side, importer, CilOpCodes.Cgt);
            case FloatOp.CompareLessUnordered: return Compared(il, side, importer, CilOpCodes.Clt_Un);
            case FloatOp.CompareGreaterUnordered: return Compared(il, side, importer, CilOpCodes.Cgt_Un);
            case FloatOp.Neg:
                Reads(il, side, importer, 1);
                il.Add(CilOpCodes.Neg);
                il.Add(CilOpCodes.Call, Bits(importer, true));

                return true;
            case FloatOp.FromInt64:
                il.Add(CilOpCodes.Ldarg, side.Parameters[1]);
                il.Add(CilOpCodes.Conv_R8);
                il.Add(CilOpCodes.Call, Bits(importer, true));

                return true;
            case FloatOp.FromUInt64:
                il.Add(CilOpCodes.Ldarg, side.Parameters[1]);
                il.Add(CilOpCodes.Conv_R_Un);
                il.Add(CilOpCodes.Call, Bits(importer, true));

                return true;
            case FloatOp.ToSingle:
                Reads(il, side, importer, 1);
                il.Add(CilOpCodes.Conv_R4);
                il.Add(CilOpCodes.Conv_R8);
                il.Add(CilOpCodes.Call, Bits(importer, true));

                return true;
            case FloatOp.ToInt64:
                Reads(il, side, importer, 1);
                il.Add(CilOpCodes.Conv_I8);

                return true;
            case FloatOp.IsFinite:
                Reads(il, side, importer, 1);
                il.Add(CilOpCodes.Call, Finite(importer));
                il.Add(CilOpCodes.Conv_U8);

                return true;
            default: return false;
        }
    }

    private static bool Binary(
        CilInstructionCollection il, MethodDefinition side, ReferenceImporter importer, CilOpCode op)
    {
        Reads(il, side, importer, 1);
        Reads(il, side, importer, 2);
        il.Add(op);
        il.Add(CilOpCodes.Call, Bits(importer, true));

        return true;
    }

    private static bool Compared(
        CilInstructionCollection il, MethodDefinition side, ReferenceImporter importer, CilOpCode op)
    {
        Reads(il, side, importer, 1);
        Reads(il, side, importer, 2);
        il.Add(op);
        il.Add(CilOpCodes.Conv_U8);

        return true;
    }

    private static string? WriteLength(
        ModuleDefinition module, MethodDefinition side, HostHandles handles)
    {
        var body = StartBody(side);
        var il = body.Instructions;
        var importer = module.DefaultImporter;
        var text = new CilLocalVariable(module.CorLibTypeFactory.String);
        body.LocalVariables.Add(text);
        var none = new CilInstructionLabel();

        il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Call, handles.Resolves);
        il.Add(CilOpCodes.Isinst, importer.ImportType(typeof(string)));
        il.Add(CilOpCodes.Stloc, text);
        il.Add(CilOpCodes.Ldloc, text);
        il.Add(CilOpCodes.Brfalse, none);
        il.Add(CilOpCodes.Ldloc, text);
        il.Add(CilOpCodes.Callvirt, Lengthing(importer));
        il.Add(CilOpCodes.Conv_U8);
        il.Add(CilOpCodes.Ret);
        none.Instruction = il.Add(CilOpCodes.Ldc_I4_0);
        il.Add(CilOpCodes.Conv_U8);
        il.Add(CilOpCodes.Ret);
        il.OptimizeMacros();

        return null;
    }

    private static void Reads(
        CilInstructionCollection il, MethodDefinition side, ReferenceImporter importer, int word)
    {
        il.Add(CilOpCodes.Ldarg, side.Parameters[word]);
        il.Add(CilOpCodes.Call, Bits(importer, false));
    }

    private static CilMethodBody StartBody(MethodDefinition side)
    {
        var body = new CilMethodBody();
        body.InitializeLocals = true;
        side.CilMethodBody = body;

        return body;
    }

    private static List<CilInstructionLabel> Arms(int count)
    {
        List<CilInstructionLabel> arms = [];
        for (var at = 0; at < count; at++) arms.Add(new CilInstructionLabel());

        return arms;
    }

    private static List<ICilLabel> Labels(List<CilInstructionLabel> arms)
    {
        return [.. arms.Cast<ICilLabel>()];
    }

    private static IMethodDescriptor Bits(ReferenceImporter importer, bool outward)
    {
        return importer.ImportMethod(
            outward
                ? typeof(BitConverter).GetMethod(nameof(BitConverter.DoubleToInt64Bits), [typeof(double)])!
                : typeof(BitConverter).GetMethod(nameof(BitConverter.Int64BitsToDouble), [typeof(long)])!);
    }

    private static IMethodDescriptor Finite(ReferenceImporter importer)
    {
        return importer.ImportMethod(
            typeof(double).GetMethod(
                nameof(double.IsFinite), BindingFlags.Public | BindingFlags.Static, [typeof(double)])
            ?? throw new EmissionException("The host has no result to whether a double is finite."));
    }

    private static IMethodDescriptor Lengthing(ReferenceImporter importer)
    {
        return importer.ImportMethod(
            typeof(string).GetProperty(nameof(string.Length))?.GetGetMethod()
            ?? throw new EmissionException("The host has no count of a string's characters."));
    }

    private static IMethodDescriptor Constructing(ReferenceImporter importer, Type type)
    {
        return importer.ImportMethod(
            type.GetConstructor(Type.EmptyTypes)
            ?? throw new EmissionException($"The host type {type.Name} declares no constructor over nothing."));
    }

    private static IMethodDescriptor Gathering(ReferenceImporter importer)
    {
        return importer.ImportMethod(
            typeof(HashSet<long>).GetConstructor(Type.EmptyTypes)
            ?? throw new EmissionException("The host has no gathering of distinct values."));
    }

    private static IMethodDescriptor Adding(ReferenceImporter importer)
    {
        return importer.ImportMethod(
            typeof(HashSet<long>).GetMethod(nameof(HashSet<long>.Add), [typeof(long)])
            ?? throw new EmissionException("The host has no adding of one value to a gathering."));
    }

    private static IMethodDescriptor Instancing(ReferenceImporter importer)
    {
        return importer.ImportMethod(
            typeof(Type).GetMethod(nameof(Type.IsInstanceOfType), [typeof(object)])
            ?? throw new EmissionException(
                "The host has no result to whether a thing it contains is of a type."));
    }

    private static IMethodDescriptor Running(ReferenceImporter importer)
    {
        return importer.ImportMethod(
            typeof(Array).GetMethod(nameof(Array.CreateInstance), [typeof(Type), typeof(int)])
            ?? throw new EmissionException("The host has no making of a run of one of its types."));
    }

    private static IMethodDescriptor Placing(ReferenceImporter importer)
    {
        return importer.ImportMethod(
            typeof(Array).GetMethod(nameof(Array.SetValue), [typeof(object), typeof(int)])
            ?? throw new EmissionException(
                "The host has no putting of one value at a position of a run it contains."));
    }

    private static IMethodDescriptor Writing(ReferenceImporter importer)
    {
        return importer.ImportMethod(
            typeof(long).GetMethod(nameof(long.ToString), Type.EmptyTypes)
            ?? throw new EmissionException("The host has no writing of a whole number's characters."));
    }

    private static IMethodDescriptor Counting(ReferenceImporter importer)
    {
        return importer.ImportMethod(
            typeof(string).GetMethod("get_Length", Type.EmptyTypes)
            ?? throw new EmissionException("The host has no count of a string's characters."));
    }

    private static IMethodDescriptor Lettering(ReferenceImporter importer)
    {
        return importer.ImportMethod(
            typeof(string).GetMethod("get_Chars", [typeof(int)])
            ?? throw new EmissionException("The host has no reading of one character of a string."));
    }

    private static IMethodDescriptor Shared(ReferenceImporter importer)
    {
        return importer.ImportMethod(
            typeof(string).GetMethod(nameof(string.Intern), [typeof(string)])
            ?? throw new EmissionException("The host has no table of strings."));
    }

    private static IMethodDescriptor Builder(ReferenceImporter importer)
    {
        return importer.ImportMethod(
            typeof(System.Text.StringBuilder).GetConstructor([typeof(int)])
            ?? throw new EmissionException("The host has no builder of a string."));
    }

    private static IMethodDescriptor Appending(ReferenceImporter importer)
    {
        return importer.ImportMethod(
            typeof(System.Text.StringBuilder).GetMethod(nameof(System.Text.StringBuilder.Append), [typeof(char)])
            ?? throw new EmissionException("The host has no adding of a character to a builder."));
    }

    private static IMethodDescriptor Finished(ReferenceImporter importer)
    {
        return importer.ImportMethod(
            typeof(System.Text.StringBuilder).GetMethod(nameof(ToString), Type.EmptyTypes)
            ?? throw new EmissionException("The host has no reading of what a builder contains."));
    }
}
