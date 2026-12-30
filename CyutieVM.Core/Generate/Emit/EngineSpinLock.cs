using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;

namespace CyutieVM.Core.Generate.Emit;

/// <summary>
/// Declares a spin lock over two values of the holder. A thread acquires it by exchange and backs off while waiting.
/// </summary>
internal sealed class EngineSpinLock
{
    private readonly FieldDefinition _owner;
    private readonly FieldDefinition _depth;

    private EngineSpinLock(MethodDefinition enters, MethodDefinition exits, FieldDefinition owner, FieldDefinition depth)
    {
        Enters = enters;
        Exits = exits;
        _owner = owner;
        _depth = depth;
    }

    /// <summary>Gets the member that takes the gate. It waits while another thread holds the gate.</summary>
    public MethodDefinition Enters { get; }

    public MethodDefinition Exits { get; }

    public static EngineSpinLock Declare(IlTarget target)
    {
        var holder = target.Holder;
        var module = holder.DeclaringModule
                     ?? throw new EmissionException("This target's holder belongs to no module.");
        var corlib = module.CorLibTypeFactory;
        var owner = new FieldDefinition(target.NextName(), EngineAccess.Field, corlib.Int32);
        var depth = new FieldDefinition(target.NextName(), EngineAccess.Field, corlib.Int32);
        holder.Fields.Add(owner);
        holder.Fields.Add(depth);

        var enters = new MethodDefinition(
            target.NextName(), EngineAccess.Member, MethodSignature.CreateStatic(corlib.Void));

        var exits = new MethodDefinition(
            target.NextName(), EngineAccess.Member, MethodSignature.CreateStatic(corlib.Void));

        holder.Methods.Add(enters);
        holder.Methods.Add(exits);
        WriteEnters(module, enters, owner, depth);
        WriteExits(module, exits, owner, depth);

        return new EngineSpinLock(enters, exits, owner, depth);
    }

    /// <summary>
    /// Writes a second acquisition of the gate in which a waiting thread parks and releases another gate meanwhile.
    /// </summary>
    public void WaitParked(MethodDefinition? parks, MethodDefinition? unparks, EngineSpinLock? releases)
    {
        var module = Enters.DeclaringModule
                     ?? throw new EmissionException("This gate's members belong to no module.");
        var importer = module.DefaultImporter;
        var reads = importer.ImportMethod(
            typeof(Volatile).GetMethod(nameof(Volatile.Read), [typeof(int).MakeByRefType()])
            ?? throw new EmissionException("The host has no volatile read of a value."));

        var writes = importer.ImportMethod(
            typeof(Volatile).GetMethod(nameof(Volatile.Write), [typeof(int).MakeByRefType(), typeof(int)])
            ?? throw new EmissionException("The host has no volatile write of a value."));

        var exchanges = importer.ImportMethod(
            typeof(Interlocked).GetMethod(
                nameof(Interlocked.CompareExchange), [typeof(int).MakeByRefType(), typeof(int), typeof(int)])
            ?? throw new EmissionException("The host has no exchange of a value."));

        var identifies = importer.ImportMethod(
            typeof(Environment).GetProperty(nameof(Environment.CurrentManagedThreadId))?.GetMethod
            ?? throw new EmissionException("The host has no identifier of the running thread."));

        var yields = importer.ImportMethod(
            typeof(Thread).GetMethod(nameof(Thread.Yield), Type.EmptyTypes)
            ?? throw new EmissionException("The host has no yield."));

        var sleeps = importer.ImportMethod(
            typeof(Thread).GetMethod(nameof(Thread.Sleep), [typeof(int)])
            ?? throw new EmissionException("The host has no sleep."));

        var ticks = importer.ImportMethod(
            typeof(Environment).GetProperty(nameof(Environment.TickCount64))?.GetMethod
            ?? throw new EmissionException("The host has no clock."));

        var body = new CilMethodBody { InitializeLocals = true };
        Enters.CilMethodBody = body;
        var taking = new CilLocalVariable(module.CorLibTypeFactory.Int32);
        var parked = new CilLocalVariable(module.CorLibTypeFactory.Int32);
        var saved = new CilLocalVariable(module.CorLibTypeFactory.Int32);
        body.LocalVariables.Add(taking);
        body.LocalVariables.Add(parked);
        body.LocalVariables.Add(saved);
        var spun = new CilLocalVariable(module.CorLibTypeFactory.Int32);
        var began = new CilLocalVariable(module.CorLibTypeFactory.Int64);
        body.LocalVariables.Add(spun);
        body.LocalVariables.Add(began);

        var il = body.Instructions;
        var waits = new CilInstructionLabel();
        var holds = new CilInstructionLabel();
        var spins = new CilInstructionLabel();
        var done = new CilInstructionLabel();

        il.Add(CilOpCodes.Call, identifies);
        il.Add(CilOpCodes.Stloc, taking);
        il.Add(CilOpCodes.Ldsflda, _owner);
        il.Add(CilOpCodes.Call, reads);
        il.Add(CilOpCodes.Ldloc, taking);
        il.Add(CilOpCodes.Bne_Un, waits);
        il.Add(CilOpCodes.Ldsfld, _depth);
        il.Add(CilOpCodes.Ldc_I4_1);
        il.Add(CilOpCodes.Add);
        il.Add(CilOpCodes.Stsfld, _depth);
        il.Add(CilOpCodes.Ret);

        waits.Instruction = il.Add(CilOpCodes.Ldsflda, _owner);
        il.Add(CilOpCodes.Ldloc, taking);
        il.Add(CilOpCodes.Ldc_I4_0);
        il.Add(CilOpCodes.Call, exchanges);
        il.Add(CilOpCodes.Brfalse, holds);
        il.Add(CilOpCodes.Ldloc, parked);
        il.Add(CilOpCodes.Brtrue, spins);
        if (parks is not null) il.Add(CilOpCodes.Call, parks);
        il.Add(CilOpCodes.Ldc_I4_1);
        il.Add(CilOpCodes.Stloc, parked);
        if (releases is not null)
        {
            var notHeld = new CilInstructionLabel();
            il.Add(CilOpCodes.Ldsflda, releases._owner);
            il.Add(CilOpCodes.Call, reads);
            il.Add(CilOpCodes.Ldloc, taking);
            il.Add(CilOpCodes.Bne_Un, notHeld);
            il.Add(CilOpCodes.Ldsfld, releases._depth);
            il.Add(CilOpCodes.Stloc, saved);
            il.Add(CilOpCodes.Ldc_I4_0);
            il.Add(CilOpCodes.Stsfld, releases._depth);
            il.Add(CilOpCodes.Ldsflda, releases._owner);
            il.Add(CilOpCodes.Ldc_I4_0);
            il.Add(CilOpCodes.Call, writes);
            notHeld.Instruction = il.Add(CilOpCodes.Nop);
        }

        spins.Instruction = AddBackoff(il, spun, began, waits, yields, sleeps, ticks);

        holds.Instruction = il.Add(CilOpCodes.Ldloc, parked);
        il.Add(CilOpCodes.Brfalse, done);
        if (releases is not null)
        {
            var kept = new CilInstructionLabel();
            il.Add(CilOpCodes.Ldloc, saved);
            il.Add(CilOpCodes.Brfalse, kept);
            il.Add(CilOpCodes.Call, releases.Enters);
            il.Add(CilOpCodes.Ldloc, saved);
            il.Add(CilOpCodes.Stsfld, releases._depth);
            kept.Instruction = il.Add(CilOpCodes.Nop);
        }

        if (unparks is not null) il.Add(CilOpCodes.Call, unparks);
        done.Instruction = il.Add(CilOpCodes.Ldc_I4_1);
        il.Add(CilOpCodes.Stsfld, _depth);
        il.Add(CilOpCodes.Ret);
        il.OptimizeMacros();
    }

    private static CilInstruction AddBackoff(
        CilInstructionCollection il, CilLocalVariable spun, CilLocalVariable began, CilInstructionLabel waits,
        IMethodDescriptor yields, IMethodDescriptor sleeps, IMethodDescriptor ticks)
    {
        const int Spins = 8;
        const int Timed = 64;
        const int Patience = 2;

        var timed = new CilInstructionLabel();
        var unstamped = new CilInstructionLabel();
        var yielding = new CilInstructionLabel();

        var first = il.Add(CilOpCodes.Ldloc, spun);
        il.Add(CilOpCodes.Ldc_I4, Timed);
        il.Add(CilOpCodes.Bge, timed);
        il.Add(CilOpCodes.Ldloc, spun);
        il.Add(CilOpCodes.Ldc_I4_1);
        il.Add(CilOpCodes.Add);
        il.Add(CilOpCodes.Stloc, spun);
        il.Add(CilOpCodes.Ldloc, spun);
        il.Add(CilOpCodes.Ldc_I4, Timed);
        il.Add(CilOpCodes.Bne_Un, unstamped);
        il.Add(CilOpCodes.Call, ticks);
        il.Add(CilOpCodes.Stloc, began);
        unstamped.Instruction = il.Add(CilOpCodes.Ldloc, spun);
        il.Add(CilOpCodes.Ldc_I4, Spins);
        il.Add(CilOpCodes.Blt, waits);
        il.Add(CilOpCodes.Br, yielding);
        timed.Instruction = il.Add(CilOpCodes.Call, ticks);
        il.Add(CilOpCodes.Ldloc, began);
        il.Add(CilOpCodes.Sub);
        il.Add(CilOpCodes.Ldc_I8, (long)Patience);
        il.Add(CilOpCodes.Blt, yielding);
        il.Add(CilOpCodes.Ldc_I4_1);
        il.Add(CilOpCodes.Call, sleeps);
        il.Add(CilOpCodes.Br, waits);
        yielding.Instruction = il.Add(CilOpCodes.Call, yields);
        il.Add(CilOpCodes.Pop);
        il.Add(CilOpCodes.Br, waits);
        return first;
    }

    private static void WriteEnters(
        ModuleDefinition module, MethodDefinition enters, FieldDefinition owner, FieldDefinition depth)
    {
        var importer = module.DefaultImporter;
        var reads = importer.ImportMethod(
            typeof(Volatile).GetMethod(nameof(Volatile.Read), [typeof(int).MakeByRefType()])
            ?? throw new EmissionException("The host has no volatile read of a value."));

        var exchanges = importer.ImportMethod(
            typeof(Interlocked).GetMethod(
                nameof(Interlocked.CompareExchange), [typeof(int).MakeByRefType(), typeof(int), typeof(int)])
            ?? throw new EmissionException("The host has no exchange of a value."));

        var identifies = importer.ImportMethod(
            typeof(Environment).GetProperty(nameof(Environment.CurrentManagedThreadId))?.GetMethod
            ?? throw new EmissionException("The host has no identifier of the running thread."));

        var yields = importer.ImportMethod(
            typeof(Thread).GetMethod(nameof(Thread.Yield), Type.EmptyTypes)
            ?? throw new EmissionException("The host has no yield."));

        var sleeps = importer.ImportMethod(
            typeof(Thread).GetMethod(nameof(Thread.Sleep), [typeof(int)])
            ?? throw new EmissionException("The host has no sleep."));

        var ticks = importer.ImportMethod(
            typeof(Environment).GetProperty(nameof(Environment.TickCount64))?.GetMethod
            ?? throw new EmissionException("The host has no clock."));

        var body = new CilMethodBody { InitializeLocals = true };
        enters.CilMethodBody = body;
        var taking = new CilLocalVariable(module.CorLibTypeFactory.Int32);
        body.LocalVariables.Add(taking);
        var spun = new CilLocalVariable(module.CorLibTypeFactory.Int32);
        var began = new CilLocalVariable(module.CorLibTypeFactory.Int64);
        body.LocalVariables.Add(spun);
        body.LocalVariables.Add(began);

        var il = body.Instructions;
        var waits = new CilInstructionLabel();
        var holds = new CilInstructionLabel();

        il.Add(CilOpCodes.Call, identifies);
        il.Add(CilOpCodes.Stloc, taking);
        il.Add(CilOpCodes.Ldsflda, owner);
        il.Add(CilOpCodes.Call, reads);
        il.Add(CilOpCodes.Ldloc, taking);
        il.Add(CilOpCodes.Bne_Un, waits);
        il.Add(CilOpCodes.Ldsfld, depth);
        il.Add(CilOpCodes.Ldc_I4_1);
        il.Add(CilOpCodes.Add);
        il.Add(CilOpCodes.Stsfld, depth);
        il.Add(CilOpCodes.Ret);

        waits.Instruction = il.Add(CilOpCodes.Ldsflda, owner);
        il.Add(CilOpCodes.Ldloc, taking);
        il.Add(CilOpCodes.Ldc_I4_0);
        il.Add(CilOpCodes.Call, exchanges);
        il.Add(CilOpCodes.Brfalse, holds);
        AddBackoff(il, spun, began, waits, yields, sleeps, ticks);

        holds.Instruction = il.Add(CilOpCodes.Ldc_I4_1);
        il.Add(CilOpCodes.Stsfld, depth);
        il.Add(CilOpCodes.Ret);
        il.OptimizeMacros();
    }

    private static void WriteExits(
        ModuleDefinition module, MethodDefinition exits, FieldDefinition owner, FieldDefinition depth)
    {
        var writes = module.DefaultImporter.ImportMethod(
            typeof(Volatile).GetMethod(nameof(Volatile.Write), [typeof(int).MakeByRefType(), typeof(int)])
            ?? throw new EmissionException("The host has no volatile write of a value."));

        var body = new CilMethodBody { InitializeLocals = true };
        exits.CilMethodBody = body;
        var il = body.Instructions;
        var kept = new CilInstructionLabel();

        il.Add(CilOpCodes.Ldsfld, depth);
        il.Add(CilOpCodes.Ldc_I4_1);
        il.Add(CilOpCodes.Sub);
        il.Add(CilOpCodes.Dup);
        il.Add(CilOpCodes.Stsfld, depth);
        il.Add(CilOpCodes.Brtrue, kept);
        il.Add(CilOpCodes.Ldsflda, owner);
        il.Add(CilOpCodes.Ldc_I4_0);
        il.Add(CilOpCodes.Call, writes);
        kept.Instruction = il.Add(CilOpCodes.Ret);
        il.OptimizeMacros();
    }
}
