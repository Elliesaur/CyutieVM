using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Generate.Forms.Routines;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Providers.Boundary;
using CyutieVM.Core.Generate.Providers.Store;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Emit.Memory;

/// <summary>Frees the ordinals of host objects that no engine location refers to.</summary>
internal sealed class UnusedHandles
{
    private const int Least = 4096;

    private readonly ModuleDefinition _module;
    private readonly FieldDefinition _values;
    private readonly FieldDefinition _counted;
    private readonly FieldDefinition? _ordinals;
    private readonly FieldDefinition _createdField;
    private readonly FieldDefinition _free;
    private readonly FieldDefinition _freed;
    private readonly FieldDefinition _given;
    private readonly FieldDefinition _allowance;
    private readonly FieldDefinition _rounds;
    private readonly FieldDefinition _marked;

    private UnusedHandles(IlTarget target, ModuleDefinition module, FieldDefinition held, FieldDefinition counted,
        FieldDefinition? ordinals)
    {
        _module = module;
        _values = held;
        _counted = counted;
        _ordinals = ordinals;

        var corlib = module.CorLibTypeFactory;
        _createdField = Field(target, corlib.Int32.MakeSzArrayType());
        _free = Field(target, corlib.Int32.MakeSzArrayType());
        _freed = Field(target, corlib.Int32);
        _given = Field(target, corlib.Int32);
        _allowance = Field(target, corlib.Int32);
        _rounds = Field(target, corlib.Int32);
        _marked = Field(target, corlib.Boolean.MakeSzArrayType());

        Opens = Member(target, MethodSignature.CreateStatic(corlib.Void));
        Marks = Member(target, MethodSignature.CreateStatic(corlib.Void, [corlib.UInt64]));
        Sweeps = Member(target, MethodSignature.CreateStatic(corlib.Void));
        Collects = target.Collected?.Forces ?? Member(target, MethodSignature.CreateStatic(corlib.Void));
        if (Collects.CilMethodBody is null)
        {
            var alone = new CilMethodBody();
            alone.Instructions.Add(CilOpCodes.Ret);
            Collects.CilMethodBody = alone;
        }
        WriteOpening();
        WriteSweeping();

        var unmarked = new CilMethodBody();
        unmarked.Instructions.Add(CilOpCodes.Ret);
        Marks.CilMethodBody = unmarked;
    }

    /// <summary>Gets the member that opens a round. Call it after every other thread is parked.</summary>
    public MethodDefinition Opens { get; }

    public MethodDefinition Marks { get; }

    /// <summary>
    /// Gets the member that frees every ordinal the round did not keep. Call it after the heap is swept.
    /// </summary>
    public MethodDefinition Sweeps { get; }

    public MethodDefinition Collects { get; }

    /// <summary>Declares the round's state and writes every member except the marking.</summary>
    public static UnusedHandles DeclaredIn(
        IlTarget target, FieldDefinition held, FieldDefinition counted, FieldDefinition? ordinals)
    {
        var module = target.Holder.DeclaringModule
                     ?? throw new EmissionException("This target's holder belongs to no module.");

        return new UnusedHandles(target, module, held, counted, ordinals);
    }

    public void Write(IlTarget target, EngineBuild build)
    {
        var chosen = build.Description.Of(Requirement.Boundary);
        var family = build.Api(Requirement.Boundary, chosen.EmitsPerSlot ? 0 : null)
            .EntriesFor(Boundaries.ConvertsValues);
        WriteMarking(
            target.Expose(family[HostValueRoutines.IsHostObject]), target.Expose(family[HostValueRoutines.ToHost]));

        if (target.Collected is not null) return;

        var access = build.Api(Requirement.Store).EntriesFor(StoredClasses.AddressableLocations);
        var hosted = StoreSite.UseHosted(access, "heap reach");
        var reach = new HeapAccess(
            target, build, target.Expose(hosted[StoreRoutines.Read]), target.Expose(hosted[StoreRoutines.Write]));
        WriteAlone(target, reach);
    }

    /// <summary>
    /// Writes a collection request for a table with no freed ordinal and enough new ones since the last collection.
    /// </summary>
    public void WritePressing(CilInstructionCollection il, IMethodDescriptor collects)
    {
        var unpressed = new CilInstructionLabel();
        il.Add(CilOpCodes.Ldsfld, _freed);
        il.Add(CilOpCodes.Brtrue, unpressed);
        il.Add(CilOpCodes.Ldsfld, _given);
        il.Add(CilOpCodes.Ldsfld, _allowance);
        il.Add(CilOpCodes.Sub);
        il.Add(CilOpCodes.Ldc_I4, Least);
        il.Add(CilOpCodes.Blt, unpressed);
        il.Add(CilOpCodes.Call, collects);
        unpressed.Instruction = il.Add(CilOpCodes.Nop);
    }

    public void WriteReused(CilMethodBody body, CilInstructionLabel appending)
    {
        var slot = Local(body, _module.CorLibTypeFactory.Int32);
        var il = body.Instructions;

        il.Add(CilOpCodes.Ldsfld, _freed);
        il.Add(CilOpCodes.Brfalse, appending);
        il.Add(CilOpCodes.Ldsfld, _freed);
        il.Add(CilOpCodes.Ldc_I4_1);
        il.Add(CilOpCodes.Sub);
        il.Add(CilOpCodes.Stsfld, _freed);
        il.Add(CilOpCodes.Ldsfld, _free);
        il.Add(CilOpCodes.Ldsfld, _freed);
        il.Add(CilOpCodes.Ldelem_I4);
        il.Add(CilOpCodes.Stloc, slot);
        il.Add(CilOpCodes.Ldsfld, _values);
        il.Add(CilOpCodes.Ldloc, slot);
        il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Stelem_Ref);
        WriteCreated(il, slot);
        if (_ordinals is not null)
        {
            il.Add(CilOpCodes.Ldsfld, _ordinals);
            il.Add(CilOpCodes.Ldarg_0);
            il.Add(CilOpCodes.Ldloc, slot);
            il.Add(CilOpCodes.Ldc_I4_1);
            il.Add(CilOpCodes.Add);
            il.Add(CilOpCodes.Conv_I8);
            il.Add(CilOpCodes.Callvirt, OrdinalsMember("set_Item", typeof(object), typeof(long)));
        }

        il.Add(CilOpCodes.Ldloc, slot);
        il.Add(CilOpCodes.Ldc_I4_1);
        il.Add(CilOpCodes.Add);
        il.Add(CilOpCodes.Conv_I8);
        il.Add(CilOpCodes.Ret);
    }

    /// <summary>Writes the record that keeps a reissued ordinal through the current round.</summary>
    public void WriteKept(CilMethodBody body, CilLocalVariable ordinal)
    {
        var il = body.Instructions;
        il.Add(CilOpCodes.Ldsfld, _createdField);
        il.Add(CilOpCodes.Ldloc, ordinal);
        il.Add(CilOpCodes.Conv_I4);
        il.Add(CilOpCodes.Ldc_I4_1);
        il.Add(CilOpCodes.Sub);
        il.Add(CilOpCodes.Ldsfld, _rounds);
        il.Add(CilOpCodes.Stelem_I4);
    }

    /// <summary>Writes the round in which a new ordinal is given out and widens the record when full.</summary>
    public void WriteAppended(CilMethodBody body)
    {
        var wider = Local(body, _createdField.Signature!.FieldType);
        var il = body.Instructions;
        var growing = new CilInstructionLabel();
        var copied = new CilInstructionLabel();
        var room = new CilInstructionLabel();

        il.Add(CilOpCodes.Ldsfld, _createdField);
        il.Add(CilOpCodes.Brfalse, growing);
        il.Add(CilOpCodes.Ldsfld, _counted);
        il.Add(CilOpCodes.Ldsfld, _createdField);
        il.Add(CilOpCodes.Ldlen);
        il.Add(CilOpCodes.Conv_I4);
        il.Add(CilOpCodes.Blt, room);

        growing.Instruction = il.Add(CilOpCodes.Ldsfld, _values);
        il.Add(CilOpCodes.Ldlen);
        il.Add(CilOpCodes.Conv_I4);
        il.Add(CilOpCodes.Newarr, _module.CorLibTypeFactory.Int32.Type);
        il.Add(CilOpCodes.Stloc, wider);
        il.Add(CilOpCodes.Ldsfld, _createdField);
        il.Add(CilOpCodes.Brfalse, copied);
        il.Add(CilOpCodes.Ldsfld, _createdField);
        il.Add(CilOpCodes.Ldloc, wider);
        il.Add(CilOpCodes.Ldsfld, _createdField);
        il.Add(CilOpCodes.Ldlen);
        il.Add(CilOpCodes.Conv_I4);
        RunWriting.Copy(body, _module, _module.CorLibTypeFactory.Int32);
        copied.Instruction = il.Add(CilOpCodes.Ldloc, wider);
        il.Add(CilOpCodes.Stsfld, _createdField);

        room.Instruction = il.Add(CilOpCodes.Nop);
        var at = Local(body, _module.CorLibTypeFactory.Int32);
        il.Add(CilOpCodes.Ldsfld, _counted);
        il.Add(CilOpCodes.Stloc, at);
        WriteCreated(il, at);
    }

    private void WriteAlone(IlTarget target, HeapAccess reach)
    {
        var body = new CilMethodBody { InitializeLocals = true };
        Collects.CilMethodBody = body;
        var il = body.Instructions;
        il.Add(CilOpCodes.Call, Opens);
        foreach (var lifetime in new[] { LifetimeClass.Activation, LifetimeClass.Dynamic, LifetimeClass.Constant })
        {
            var run = reach.Whole(lifetime);
            var position = Local(body, _module.CorLibTypeFactory.UInt64);
            var done = new CilInstructionLabel();

            il.Add(CilOpCodes.Ldc_I8, run.From);
            il.Add(CilOpCodes.Stloc, position);
            var tested = il.Add(CilOpCodes.Ldloc, position);
            il.Add(CilOpCodes.Ldc_I8, run.To);
            il.Add(CilOpCodes.Bge_Un, done);
            reach.ReadRoot(body, lifetime, position, null);
            il.Add(CilOpCodes.Call, Marks);
            il.Add(CilOpCodes.Ldloc, position);
            il.Add(CilOpCodes.Ldc_I8, 1L);
            il.Add(CilOpCodes.Add);
            il.Add(CilOpCodes.Stloc, position);
            il.Add(CilOpCodes.Br, new CilInstructionLabel(tested));
            done.Instruction = il.Add(CilOpCodes.Nop);
        }

        target.WriteEveryStateWord(il, null, _ => code => code.Add(CilOpCodes.Call, Marks));
        il.Add(CilOpCodes.Call, Sweeps);
        il.Add(CilOpCodes.Ret);
    }

    private void WriteMarking(MethodDefinition holds, MethodDefinition carried)
    {
        var body = new CilMethodBody { InitializeLocals = true };
        Marks.CilMethodBody = body;
        var marked = Local(body, _marked.Signature!.FieldType);
        var ordinal = Local(body, _module.CorLibTypeFactory.Int64);
        var il = body.Instructions;
        var done = new CilInstructionLabel();

        il.Add(CilOpCodes.Ldsfld, _marked);
        il.Add(CilOpCodes.Stloc, marked);
        il.Add(CilOpCodes.Ldloc, marked);
        il.Add(CilOpCodes.Brfalse, done);
        WriteRequest(il, holds);
        il.Add(CilOpCodes.Brfalse, done);
        WriteRequest(il, carried);
        il.Add(CilOpCodes.Stloc, ordinal);
        il.Add(CilOpCodes.Ldloc, ordinal);
        il.Add(CilOpCodes.Ldc_I8, 1L);
        il.Add(CilOpCodes.Blt, done);
        il.Add(CilOpCodes.Ldloc, ordinal);
        il.Add(CilOpCodes.Ldloc, marked);
        il.Add(CilOpCodes.Ldlen);
        il.Add(CilOpCodes.Conv_I8);
        il.Add(CilOpCodes.Bgt, done);
        il.Add(CilOpCodes.Ldloc, marked);
        il.Add(CilOpCodes.Ldloc, ordinal);
        il.Add(CilOpCodes.Conv_I4);
        il.Add(CilOpCodes.Ldc_I4_1);
        il.Add(CilOpCodes.Sub);
        il.Add(CilOpCodes.Ldc_I4_1);
        il.Add(CilOpCodes.Stelem_I1);
        done.Instruction = il.Add(CilOpCodes.Ret);
        il.OptimizeMacros();
    }

    private static void WriteRequest(CilInstructionCollection il, MethodDefinition routine)
    {
        il.Add(CilOpCodes.Ldarg_0);
        for (var extra = 1; extra < routine.Signature!.ParameterTypes.Count; extra++) il.Add(CilOpCodes.Ldnull);
        il.Add(CilOpCodes.Call, routine);
    }

    private void WriteCreated(CilInstructionCollection il, CilLocalVariable slot)
    {
        il.Add(CilOpCodes.Ldsfld, _createdField);
        il.Add(CilOpCodes.Ldloc, slot);
        il.Add(CilOpCodes.Ldsfld, _rounds);
        il.Add(CilOpCodes.Stelem_I4);
        il.Add(CilOpCodes.Ldsfld, _given);
        il.Add(CilOpCodes.Ldc_I4_1);
        il.Add(CilOpCodes.Add);
        il.Add(CilOpCodes.Stsfld, _given);
    }

    private void WriteOpening()
    {
        var body = new CilMethodBody();
        Opens.CilMethodBody = body;
        var il = body.Instructions;

        il.Add(CilOpCodes.Ldsfld, _rounds);
        il.Add(CilOpCodes.Ldc_I4_1);
        il.Add(CilOpCodes.Add);
        il.Add(CilOpCodes.Stsfld, _rounds);
        il.Add(CilOpCodes.Ldsfld, _counted);
        il.Add(CilOpCodes.Newarr, _module.CorLibTypeFactory.Boolean.Type);
        il.Add(CilOpCodes.Stsfld, _marked);
        il.Add(CilOpCodes.Ret);
        il.OptimizeMacros();
    }

    private void WriteSweeping()
    {
        var corlib = _module.CorLibTypeFactory;
        var body = new CilMethodBody { InitializeLocals = true };
        Sweeps.CilMethodBody = body;
        var marked = Local(body, _marked.Signature!.FieldType);
        var reach = Local(body, corlib.Int32);
        var each = Local(body, corlib.Int32);
        var wider = Local(body, _free.Signature!.FieldType);
        var live = Local(body, corlib.Int32);

        var il = body.Instructions;
        var alive = new CilInstructionLabel();
        var finished = new CilInstructionLabel();
        var bounded = new CilInstructionLabel();
        var tested = new CilInstructionLabel();
        var next = new CilInstructionLabel();
        var growing = new CilInstructionLabel();
        var copied = new CilInstructionLabel();
        var push = new CilInstructionLabel();

        il.Add(CilOpCodes.Ldsfld, _marked);
        il.Add(CilOpCodes.Stloc, marked);
        il.Add(CilOpCodes.Ldloc, marked);
        il.Add(CilOpCodes.Brfalse, finished);
        il.Add(CilOpCodes.Ldsfld, _counted);
        il.Add(CilOpCodes.Stloc, reach);
        il.Add(CilOpCodes.Ldloc, reach);
        il.Add(CilOpCodes.Ldloc, marked);
        il.Add(CilOpCodes.Ldlen);
        il.Add(CilOpCodes.Conv_I4);
        il.Add(CilOpCodes.Ble, bounded);
        il.Add(CilOpCodes.Ldloc, marked);
        il.Add(CilOpCodes.Ldlen);
        il.Add(CilOpCodes.Conv_I4);
        il.Add(CilOpCodes.Stloc, reach);

        bounded.Instruction = il.Add(CilOpCodes.Ldc_I4_0);
        il.Add(CilOpCodes.Stloc, each);
        tested.Instruction = il.Add(CilOpCodes.Ldloc, each);
        il.Add(CilOpCodes.Ldloc, reach);
        il.Add(CilOpCodes.Bge, finished);

        il.Add(CilOpCodes.Ldsfld, _values);
        il.Add(CilOpCodes.Ldloc, each);
        il.Add(CilOpCodes.Ldelem_Ref);
        il.Add(CilOpCodes.Brfalse, next);
        il.Add(CilOpCodes.Ldloc, marked);
        il.Add(CilOpCodes.Ldloc, each);
        il.Add(CilOpCodes.Ldelem_U1);
        il.Add(CilOpCodes.Brtrue, alive);
        il.Add(CilOpCodes.Ldsfld, _createdField);
        il.Add(CilOpCodes.Ldloc, each);
        il.Add(CilOpCodes.Ldelem_I4);
        il.Add(CilOpCodes.Ldsfld, _rounds);
        il.Add(CilOpCodes.Ldc_I4_1);
        il.Add(CilOpCodes.Sub);
        il.Add(CilOpCodes.Bge, next);

        if (_ordinals is not null)
        {
            il.Add(CilOpCodes.Ldsfld, _ordinals);
            il.Add(CilOpCodes.Ldsfld, _values);
            il.Add(CilOpCodes.Ldloc, each);
            il.Add(CilOpCodes.Ldelem_Ref);
            il.Add(CilOpCodes.Callvirt, OrdinalsMember("Remove", typeof(object)));
            il.Add(CilOpCodes.Pop);
        }

        il.Add(CilOpCodes.Ldsfld, _values);
        il.Add(CilOpCodes.Ldloc, each);
        il.Add(CilOpCodes.Ldnull);
        il.Add(CilOpCodes.Stelem_Ref);

        il.Add(CilOpCodes.Ldsfld, _free);
        il.Add(CilOpCodes.Brfalse, growing);
        il.Add(CilOpCodes.Ldsfld, _freed);
        il.Add(CilOpCodes.Ldsfld, _free);
        il.Add(CilOpCodes.Ldlen);
        il.Add(CilOpCodes.Conv_I4);
        il.Add(CilOpCodes.Blt, push);
        growing.Instruction = il.Add(CilOpCodes.Ldsfld, _values);
        il.Add(CilOpCodes.Ldlen);
        il.Add(CilOpCodes.Conv_I4);
        il.Add(CilOpCodes.Newarr, corlib.Int32.Type);
        il.Add(CilOpCodes.Stloc, wider);
        il.Add(CilOpCodes.Ldsfld, _free);
        il.Add(CilOpCodes.Brfalse, copied);
        il.Add(CilOpCodes.Ldsfld, _free);
        il.Add(CilOpCodes.Ldloc, wider);
        il.Add(CilOpCodes.Ldsfld, _freed);
        RunWriting.Copy(body, _module, _module.CorLibTypeFactory.Int32);
        copied.Instruction = il.Add(CilOpCodes.Ldloc, wider);
        il.Add(CilOpCodes.Stsfld, _free);

        push.Instruction = il.Add(CilOpCodes.Ldsfld, _free);
        il.Add(CilOpCodes.Ldsfld, _freed);
        il.Add(CilOpCodes.Ldloc, each);
        il.Add(CilOpCodes.Stelem_I4);
        il.Add(CilOpCodes.Ldsfld, _freed);
        il.Add(CilOpCodes.Ldc_I4_1);
        il.Add(CilOpCodes.Add);
        il.Add(CilOpCodes.Stsfld, _freed);
        il.Add(CilOpCodes.Br, next);

        alive.Instruction = il.Add(CilOpCodes.Ldloc, live);
        il.Add(CilOpCodes.Ldc_I4_1);
        il.Add(CilOpCodes.Add);
        il.Add(CilOpCodes.Stloc, live);

        next.Instruction = il.Add(CilOpCodes.Ldloc, each);
        il.Add(CilOpCodes.Ldc_I4_1);
        il.Add(CilOpCodes.Add);
        il.Add(CilOpCodes.Stloc, each);
        il.Add(CilOpCodes.Br, tested);

        finished.Instruction = il.Add(CilOpCodes.Ldloc, live);
        il.Add(CilOpCodes.Stsfld, _allowance);
        il.Add(CilOpCodes.Ldc_I4_0);
        il.Add(CilOpCodes.Stsfld, _given);
        il.Add(CilOpCodes.Ldnull);
        il.Add(CilOpCodes.Stsfld, _marked);
        il.Add(CilOpCodes.Ret);
        il.OptimizeMacros();
    }

    private IMethodDescriptor OrdinalsMember(string name, params Type[] parameters)
    {
        return _module.DefaultImporter.ImportMethod(
            typeof(Dictionary<object, long>).GetMethod(name, parameters)
            ?? throw new EmissionException($"The host has no '{name}' on its table of ordinals."));
    }

    private static FieldDefinition Field(IlTarget target, TypeSignature type)
    {
        var field = new FieldDefinition(target.NextName(), EngineAccess.Field, type);
        target.Holder.Fields.Add(field);

        return field;
    }

    private static MethodDefinition Member(IlTarget target, MethodSignature signature)
    {
        var member = new MethodDefinition(target.NextName(), EngineAccess.Member, signature);
        member.Parameters.PullUpdatesFromMethodSignature();
        target.Holder.Methods.Add(member);

        return member;
    }

    private static CilLocalVariable Local(CilMethodBody body, TypeSignature type)
    {
        var local = new CilLocalVariable(type);
        body.LocalVariables.Add(local);

        return local;
    }
}
