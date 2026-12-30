using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Cil.Extensions;
using CyutieVM.Core.Compile.Layout;
using CyutieVM.Core.Vm;
using FieldAttributes = AsmResolver.PE.DotNet.Metadata.Tables.FieldAttributes;
using MethodAttributes = AsmResolver.PE.DotNet.Metadata.Tables.MethodAttributes;

namespace CyutieVM.Core.Compile.Statics;

/// <summary>
///     Rewrites a module to run each runnable type initializer with effects at the first use of its type. One dissolved
///     static cell guards it.
/// </summary>
internal static class StaticInitializerGuards
{
    public const string RunHelperPrefix = "<cctor_run>";

    // The states are tested by order because an equality with a constant is hashed. A hash of a state would be taken
    // for a number of the program.
    private const int Running = 1;

    private const int Failed = 2;

    private const int Done = 3;

    public static GuardRestore Instrument(
        ModuleDefinition module, IReadOnlyList<StaticLayout.GuardedInitializer> guarded, GuardMembers? given = null)
    {
        var restore = new GuardRestore();
        if (guarded.Count == 0)
            return restore;

        var byType = new Dictionary<TypeDefinition, MethodDefinition>(ReferenceEqualityComparer.Instance);
        var helpers = new HashSet<MethodDefinition>(ReferenceEqualityComparer.Instance);
        var importer = new ReferenceImporter(module);
        var begin = importer.ImportMethod(
            typeof(TypeInitializerGuard).GetMethod(nameof(TypeInitializerGuard.Begin))!);
        var end = importer.ImportMethod(
            typeof(TypeInitializerGuard).GetMethod(nameof(TypeInitializerGuard.End))!);

        var int32 = module.CorLibTypeFactory.Int32;
        var exception = importer.ImportTypeSignature(typeof(Exception));
        for (var i = 0; i < guarded.Count; i++)
        {
            var g = guarded[i];
            var guard = i;
            var (guardField, faultField, helper) = (given ?? new GuardMembers()).For(
                g.Type,
                guard,
                g.Cctor,
                () => new FieldDefinition(
                    $"<cctor_guard>{g.Type.Name}",
                    FieldAttributes.Private | FieldAttributes.Static,
                    new FieldSignature(int32)),
                () => new FieldDefinition(
                    $"<cctor_fault>{g.Type.Name}",
                    FieldAttributes.Private | FieldAttributes.Static,
                    new FieldSignature(exception)),
                (field, fault) => BuildGuardHelper(module, g.Type, field, fault, guard, g.Cctor, begin, end));
            g.Type.Fields.Add(guardField);
            restore.TrackAddedField(g.Type, guardField);
            g.Type.Fields.Add(faultField);
            restore.TrackAddedField(g.Type, faultField);

            g.Type.Methods.Add(helper);
            restore.TrackAddedMethod(g.Type, helper);
            byType[g.Type] = helper;
            helpers.Add(helper);
        }

        var guardedTypes = new HashSet<TypeDefinition>(byType.Keys, ReferenceEqualityComparer.Instance);
        var inner = InnerMethods.Of(module, guardedTypes);

        // The run helpers are skipped because they have to touch their own guard field and call their own .cctor.
        foreach (var type in module.GetAllTypes())
        foreach (var method in type.Methods)
        {
            if (method.CilMethodBody is not { } body || helpers.Contains(method))
                continue;
            // A .cctor is never guarded against its own type because the guard calls it. It is still guarded against
            // other types it touches.
            var isCctor = method is { IsConstructor: true, IsStatic: true };
            RewriteBody(body, method, byType, guardedTypes, inner, isCctor, restore);
        }

        return restore;
    }

    private static MethodDefinition BuildGuardHelper(
        ModuleDefinition module, TypeDefinition type, FieldDefinition guardField, FieldDefinition faultField,
        int guard, MethodDefinition cctor, IMethodDescriptor begin, IMethodDescriptor end)
    {
        var importer = new ReferenceImporter(module);
        var failure = importer.ImportMethod(
            typeof(TypeInitializationException).GetConstructor([typeof(string), typeof(Exception)])!);

        var helper = new MethodDefinition(
            $"{RunHelperPrefix}{type.Name}",
            MethodAttributes.Private | MethodAttributes.Static | MethodAttributes.HideBySig,
            MethodSignature.CreateStatic(module.CorLibTypeFactory.Void));
        var body = new CilMethodBody();
        helper.CilMethodBody = body;

        var raised = new CilLocalVariable(importer.ImportTypeSignature(typeof(Exception)));
        body.LocalVariables.Add(raised);
        var state = new CilLocalVariable(module.CorLibTypeFactory.Int32);
        body.LocalVariables.Add(state);

        var ret = new CilInstruction(CilOpCodes.Ret);
        var thrown = new CilInstruction(CilOpCodes.Ldstr, type.FullName);
        var waited = new CilInstruction(CilOpCodes.Ldsfld, guardField);
        var tryStart = new CilInstruction(CilOpCodes.Call, cctor);
        var handlerStart = new CilInstruction(CilOpCodes.Stloc, raised);
        var done = new CilInstruction(CilOpCodes.Ldc_I4, Done);

        var ins = body.Instructions;

        // The state is read once. Another thread may finish between two reads and would look like a failure.
        ins.Add(new CilInstruction(CilOpCodes.Ldsfld, guardField));
        ins.Add(new CilInstruction(CilOpCodes.Stloc, state));
        ins.Add(new CilInstruction(CilOpCodes.Ldloc, state));
        ins.Add(new CilInstruction(CilOpCodes.Ldc_I4, Done));
        ins.Add(new CilInstruction(CilOpCodes.Bge, ret.CreateLabel()));
        ins.Add(new CilInstruction(CilOpCodes.Ldloc, state));
        ins.Add(new CilInstruction(CilOpCodes.Ldc_I4, Failed));
        ins.Add(new CilInstruction(CilOpCodes.Bge, thrown.CreateLabel()));
        ins.Add(new CilInstruction(CilOpCodes.Ldc_I4, guard));
        ins.Add(new CilInstruction(CilOpCodes.Call, begin));
        ins.Add(new CilInstruction(CilOpCodes.Ldc_I4_0));
        ins.Add(new CilInstruction(CilOpCodes.Ble, waited.CreateLabel()));
        ins.Add(new CilInstruction(CilOpCodes.Ldsfld, guardField));
        ins.Add(new CilInstruction(CilOpCodes.Ldc_I4_0));
        ins.Add(new CilInstruction(CilOpCodes.Bgt, ret.CreateLabel()));
        ins.Add(new CilInstruction(CilOpCodes.Ldc_I4, Running));
        ins.Add(new CilInstruction(CilOpCodes.Stsfld, guardField));

        ins.Add(tryStart);
        ins.Add(new CilInstruction(CilOpCodes.Leave, done.CreateLabel()));

        ins.Add(handlerStart);
        ins.Add(new CilInstruction(CilOpCodes.Ldloc, raised));
        ins.Add(new CilInstruction(CilOpCodes.Stsfld, faultField));
        ins.Add(new CilInstruction(CilOpCodes.Ldc_I4, Failed));
        ins.Add(new CilInstruction(CilOpCodes.Stsfld, guardField));
        ins.Add(new CilInstruction(CilOpCodes.Ldc_I4, guard));
        ins.Add(new CilInstruction(CilOpCodes.Call, end));
        ins.Add(new CilInstruction(CilOpCodes.Ldstr, type.FullName));
        ins.Add(new CilInstruction(CilOpCodes.Ldloc, raised));
        ins.Add(new CilInstruction(CilOpCodes.Newobj, failure));
        ins.Add(new CilInstruction(CilOpCodes.Throw));

        ins.Add(done);
        ins.Add(new CilInstruction(CilOpCodes.Stsfld, guardField));
        ins.Add(new CilInstruction(CilOpCodes.Ldc_I4, guard));
        ins.Add(new CilInstruction(CilOpCodes.Call, end));
        ins.Add(new CilInstruction(CilOpCodes.Ret));

        ins.Add(waited);
        ins.Add(new CilInstruction(CilOpCodes.Ldc_I4, Failed));
        ins.Add(new CilInstruction(CilOpCodes.Blt, ret.CreateLabel()));
        ins.Add(new CilInstruction(CilOpCodes.Ldsfld, guardField));
        ins.Add(new CilInstruction(CilOpCodes.Ldc_I4, Done));
        ins.Add(new CilInstruction(CilOpCodes.Bge, ret.CreateLabel()));

        ins.Add(thrown);
        ins.Add(new CilInstruction(CilOpCodes.Ldsfld, faultField));
        ins.Add(new CilInstruction(CilOpCodes.Newobj, failure));
        ins.Add(new CilInstruction(CilOpCodes.Throw));

        ins.Add(ret);

        body.ExceptionHandlers.Add(new CilExceptionHandler
        {
            HandlerType = CilExceptionHandlerType.Exception,
            TryStart = tryStart.CreateLabel(),
            TryEnd = handlerStart.CreateLabel(),
            HandlerStart = handlerStart.CreateLabel(),
            HandlerEnd = done.CreateLabel(),
            ExceptionType = importer.ImportType(typeof(Exception))
        });

        body.SortExceptionHandlers();
        return helper;
    }

    // Site guards are inserted from the back to keep earlier indices valid. The entry guard goes in last at index 0 and
    // runs before any guard at that index.
    private static bool RewriteBody(
        CilMethodBody body, MethodDefinition method,
        IReadOnlyDictionary<TypeDefinition, MethodDefinition> byType,
        HashSet<TypeDefinition> guardedTypes,
        HashSet<MethodDefinition> inner,
        bool isCctor, GuardRestore restore)
    {
        var ins = body.Instructions;
        var sites = new List<(int Index, TypeDefinition Type)>();
        for (var i = 0; i < ins.Count; i++)
        {
            var cur = ins[i];
            var trigger = TriggerType(cur, guardedTypes);
            // The entry guard covers static accesses to the method's own type. A beforefieldinit type has none and its
            // methods guard each access instead. Its initializer does not.
            if (trigger is not null
                && (!ReferenceEquals(trigger, method.DeclaringType) || (trigger.IsBeforeFieldInit && !isCctor)))
                sites.Add((i, trigger));
        }

        var needsEntryGuard =
            !isCctor && method.DeclaringType is { IsBeforeFieldInit: false } declaring && byType.ContainsKey(declaring)
            && !inner.Contains(method);

        if (sites.Count == 0 && !needsEntryGuard)
            return false;

        restore.TrackBody(body);

        // Splice from the back to keep the earlier indices valid.
        foreach (var (index, type) in sites.OrderByDescending(s => s.Index))
            InsertSiteGuard(body, ins, index, byType[type], restore);

        // The entry guard is inserted last to end up first. The stack is empty at method entry.
        if (needsEntryGuard)
            ins.Insert(0, new CilInstruction(CilOpCodes.Call, byType[method.DeclaringType!]));

        ins.CalculateOffsets();
        return true;
    }

    // The trigger moves after the guard to keep branches and handlers leading to the guard. A stsfld value is spilled
    // to a local because values left on the stack demote the method.
    private static void InsertSiteGuard(
        CilMethodBody body, CilInstructionCollection ins, int index, MethodDefinition helper, GuardRestore restore)
    {
        var trigger = ins[index];
        var moved = new CilInstruction(trigger.OpCode, trigger.Operand);
        if (trigger.OpCode.Code == CilCode.Stsfld
            && trigger.Operand is FieldDefinition { Signature: { } sig })
        {
            var spill = body.Declare(new CilLocalVariable(sig.FieldType));
            restore.TrackAddedLocal(body, spill);
            trigger.Become(CilOpCodes.Stloc, spill);
            ins.InsertRange(index + 1, [
                new CilInstruction(CilOpCodes.Call, helper),
                new CilInstruction(CilOpCodes.Ldloc, spill),
                moved
            ]);
            return;
        }

        trigger.Become(CilOpCodes.Call, helper);
        ins.Insert(index + 1, moved);
    }

    // A type is triggered by a static field access and a precisely initialized type also by newobj. A beforefieldinit
    // type waits for its first field access.
    private static TypeDefinition? TriggerType(CilInstruction ins, HashSet<TypeDefinition> guardedTypes)
    {
        switch (ins.OpCode.Code)
        {
            case CilCode.Ldsfld or CilCode.Stsfld or CilCode.Ldsflda
                when ins.Operand is FieldDefinition { IsStatic: true, DeclaringType: { } dt }:
                return guardedTypes.Contains(dt) ? dt : null;
            case CilCode.Newobj when ins.Operand is MethodDefinition { DeclaringType: { IsBeforeFieldInit: false } dt }:
                return guardedTypes.Contains(dt) ? dt : null;
            default:
                return null;
        }
    }
}
