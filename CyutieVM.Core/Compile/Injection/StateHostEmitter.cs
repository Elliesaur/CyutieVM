using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.DotNet.Signatures;
using CyutieVM.Core.Compile.Describing;
using CyutieVM.Core.Compile.Builder;

namespace CyutieVM.Core.Compile.Injection;

internal static class StateHostEmitter
{
    public static void Rewrite(
        ModuleDefinition target, TypeDefinition state, MethodDefinition load, MethodDefinition store,
        ulong seed)
    {
        var frames = FieldNamed(state, "frames");
        var band = FieldNamed(state, "band");
        var step = FieldNamed(state, "_step");
        var first = FieldNamed(state, "_first");

        Load(target, load, LoadsField(load, frames), LoadsField(load, band),
            () => Field(load, step), () => Field(load, first), seed);
        Store(target, store, LoadsField(store, frames), LoadsField(store, band),
            () => Field(store, step), () => Field(store, first), seed);
    }

    public static void RewriteChosenWord(ModuleDefinition target, MethodDefinition made, ulong seed)
    {
        var body = new CilMethodBody { InitializeLocals = true };
        made.CilMethodBody = body;
        var il = body.Instructions;

        var key = FindParameter(made, "s");
        var which = FindParameter(made, "which");

        ExpressionEmission.Emit(
            il, body, target.CorLibTypeFactory.UInt64,
            DerivationForms.Choose(SeedWordDescription.Expression, seed),
            new Dictionary<string, Action>(StringComparer.Ordinal)
            {
                [SeedWordDescription.Seed] = () => il.Add(CilOpCodes.Ldarg, key),

                [SeedWordDescription.Which] = () =>
                {
                    il.Add(CilOpCodes.Ldarg, which);
                    il.Add(CilOpCodes.Conv_I8);
                }
            });

        il.Add(CilOpCodes.Ret);
        il.CalculateOffsets();
    }

    public static void RewriteDispatchState(
        ModuleDefinition target, MethodDefinition made,
        IMethodDescriptor drawStep, IMethodDescriptor drawFirst, IMethodDescriptor drawSecond, ulong seed)
    {
        var body = new CilMethodBody { InitializeLocals = true };
        made.CilMethodBody = body;
        var il = body.Instructions;

        var state = FindParameter(made, "state");
        var key = FindParameter(made, "seed");

        void Chosen(IMethodDescriptor draw)
        {
            il.Add(CilOpCodes.Ldarg, key);
            il.Add(CilOpCodes.Call, draw);
        }

        ExpressionEmission.Emit(
            il, body, target.CorLibTypeFactory.UInt64,
            DerivationForms.Choose(DispatchStateDescription.Expression, seed),
            new Dictionary<string, Action>(StringComparer.Ordinal)
            {
                [DispatchStateDescription.State] = () => il.Add(CilOpCodes.Ldarg, state),
                [MixingDescription.Step] = () => Chosen(drawStep),
                [MixingDescription.First] = () => Chosen(drawFirst),
                [MixingDescription.Second] = () => Chosen(drawSecond)
            });

        il.Add(CilOpCodes.Ret);
        il.CalculateOffsets();
    }

    /// <summary>Rewrites the routine that writes an array of values into the heap.</summary>
    public static void RewriteLayout(
        ModuleDefinition target, TypeDefinition variant, MethodDefinition made,
        IMethodDescriptor load, IMethodDescriptor store, IMethodDescriptor cursor, IMethodDescriptor laid,
        int lengthOffset, int elementBase)
    {
        var body = new CilMethodBody { InitializeLocals = true };
        made.CilMethodBody = body;
        var il = body.Instructions;

        var geometry = FieldNamed(variant, "_memory");
        var heap = FieldNamed(variant, "_heap");

        var at = new CilLocalVariable(target.CorLibTypeFactory.Int64);
        var index = new CilLocalVariable(target.CorLibTypeFactory.Int32);
        body.LocalVariables.Add(at);
        body.LocalVariables.Add(index);

        var elements = FindParameter(made, "elements");

        void PushCursor()
        {
            il.Add(CilOpCodes.Ldarg_0);
            il.Add(CilOpCodes.Ldfld, geometry);
            il.Add(CilOpCodes.Callvirt, cursor);
            il.Add(CilOpCodes.Conv_I8);
        }

        // The array goes in the collected heap when there is one and at the cursor otherwise.
        var bumped = new CilInstruction(CilOpCodes.Nop);
        var placed = new CilInstruction(CilOpCodes.Nop);
        il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Ldfld, heap);
        il.Add(CilOpCodes.Brfalse, bumped.CreateLabel());

        il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Ldfld, heap);
        il.Add(CilOpCodes.Ldc_I4, elementBase);
        il.Add(CilOpCodes.Ldarg, elements);
        il.Add(CilOpCodes.Ldlen);
        il.Add(CilOpCodes.Conv_I4);
        il.Add(CilOpCodes.Add);
        il.Add(CilOpCodes.Call, laid);
        il.Add(CilOpCodes.Stloc, at);
        il.Add(CilOpCodes.Br, placed.CreateLabel());

        il.Add(bumped);
        il.Add(CilOpCodes.Ldarg_0);
        PushCursor();
        il.Add(CilOpCodes.Call, load);
        il.Add(CilOpCodes.Stloc, at);

        il.Add(placed);

        il.Add(CilOpCodes.Ldarg_0);
        Offset(il, at, lengthOffset);
        il.Add(CilOpCodes.Ldarg, elements);
        il.Add(CilOpCodes.Ldlen);
        il.Add(CilOpCodes.Conv_I8);
        il.Add(CilOpCodes.Call, store);

        il.Add(CilOpCodes.Ldc_I4_0);
        il.Add(CilOpCodes.Stloc, index);

        var test = new CilInstruction(CilOpCodes.Nop);
        var top = new CilInstruction(CilOpCodes.Nop);
        il.Add(CilOpCodes.Br, test.CreateLabel());

        il.Add(top);
        il.Add(CilOpCodes.Ldarg_0);
        Offset(il, at, elementBase);
        il.Add(CilOpCodes.Ldloc, index);
        il.Add(CilOpCodes.Conv_I8);
        il.Add(CilOpCodes.Add);
        il.Add(CilOpCodes.Ldarg, elements);
        il.Add(CilOpCodes.Ldloc, index);
        il.Add(CilOpCodes.Ldelem_I8);
        il.Add(CilOpCodes.Call, store);

        il.Add(CilOpCodes.Ldloc, index);
        il.Add(CilOpCodes.Ldc_I4_1);
        il.Add(CilOpCodes.Add);
        il.Add(CilOpCodes.Stloc, index);

        il.Add(test);
        il.Add(CilOpCodes.Ldloc, index);
        il.Add(CilOpCodes.Ldarg, elements);
        il.Add(CilOpCodes.Ldlen);
        il.Add(CilOpCodes.Conv_I4);
        il.Add(CilOpCodes.Blt, top.CreateLabel());

        // Without a collected heap the cursor is moved past the array.
        var done = new CilInstruction(CilOpCodes.Nop);
        il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Ldfld, heap);
        il.Add(CilOpCodes.Brtrue, done.CreateLabel());

        il.Add(CilOpCodes.Ldarg_0);
        PushCursor();
        Offset(il, at, elementBase);
        il.Add(CilOpCodes.Ldarg, elements);
        il.Add(CilOpCodes.Ldlen);
        il.Add(CilOpCodes.Conv_I8);
        il.Add(CilOpCodes.Add);
        il.Add(CilOpCodes.Call, store);

        il.Add(done);
        il.Add(CilOpCodes.Ldloc, at);
        il.Add(CilOpCodes.Ret);

        il.CalculateOffsets();
    }

    private static void Offset(CilInstructionCollection il, CilLocalVariable at, int offset)
    {
        il.Add(CilOpCodes.Ldloc, at);
        if (offset == 0) return;

        il.Add(CilOpCodes.Ldc_I8, (long)offset);
        il.Add(CilOpCodes.Add);
    }

    /// <summary>Rewrites the state's constructor that makes its bands and cloaks the frames.</summary>
    public static void RewriteState(
        ModuleDefinition target, TypeDefinition state, MethodDefinition made,
        IMethodDescriptor drawStep, IMethodDescriptor drawFirst,
        IMethodDescriptor ceiling, IMethodDescriptor registerCount, ulong seed)
    {
        var cell = target.CorLibTypeFactory.Int64;
        var body = new CilMethodBody { InitializeLocals = true };
        made.CilMethodBody = body;
        var il = body.Instructions;

        var at = new CilLocalVariable(target.CorLibTypeFactory.Int32);
        var scratch = new CilLocalVariable(cell);
        body.LocalVariables.Add(at);
        body.LocalVariables.Add(scratch);

        var frames = FieldNamed(state, "frames");
        var band = FieldNamed(state, "band");
        var file = FieldNamed(state, "registers");
        var step = FieldNamed(state, "_step");
        var first = FieldNamed(state, "_first");

        var given = FindParameter(made, "b");
        var key = FindParameter(made, "k");
        var geometry = FindParameter(made, "memory");
        var registers = FindParameter(made, "registers");

        il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Call,
            target.DefaultImporter.ImportMethod(typeof(object).GetConstructor(Type.EmptyTypes)!));

        // The step is chosen once because every memory access uses it.
        StoreField(il, step, () =>
        {
            il.Add(CilOpCodes.Ldarg, key);
            il.Add(CilOpCodes.Call, drawStep);
        });
        StoreField(il, first, () =>
        {
            il.Add(CilOpCodes.Ldarg, key);
            il.Add(CilOpCodes.Call, drawFirst);
        });

        StoreField(il, file, () =>
        {
            il.Add(CilOpCodes.Ldarg, registers);
            il.Add(CilOpCodes.Callvirt, registerCount);
            il.Add(CilOpCodes.Newarr, cell.Type);
        });
        StoreField(il, band, () => il.Add(CilOpCodes.Ldarg, given));
        StoreField(il, frames, () =>
        {
            il.Add(CilOpCodes.Ldarg, geometry);
            il.Add(CilOpCodes.Callvirt, ceiling);
            il.Add(CilOpCodes.Newarr, cell.Type);
        });

        // The register file starts at zero. Each frame cell starts as the cloaked zero for its address.
        il.Add(CilOpCodes.Ldc_I4_0);
        il.Add(CilOpCodes.Stloc, at);

        var test = new CilInstruction(CilOpCodes.Nop);
        var top = new CilInstruction(CilOpCodes.Nop);
        il.Add(CilOpCodes.Br, test.CreateLabel());

        il.Add(top);
        il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Ldfld, frames);
        il.Add(CilOpCodes.Ldloc, at);
        CellMaskEmission.Emit(
            il, body, cell, seed,
            () => il.Add(CilOpCodes.Ldarg, key),
            () =>
            {
                il.Add(CilOpCodes.Ldloc, at);
                il.Add(CilOpCodes.Conv_I8);
            },
            () =>
            {
                il.Add(CilOpCodes.Ldarg_0);
                il.Add(CilOpCodes.Ldfld, step);
            },
            () =>
            {
                il.Add(CilOpCodes.Ldarg_0);
                il.Add(CilOpCodes.Ldfld, first);
            });
        il.Add(CilOpCodes.Stelem_I8);

        il.Add(CilOpCodes.Ldloc, at);
        il.Add(CilOpCodes.Ldc_I4_1);
        il.Add(CilOpCodes.Add);
        il.Add(CilOpCodes.Stloc, at);

        il.Add(test);
        il.Add(CilOpCodes.Ldloc, at);
        il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Ldfld, frames);
        il.Add(CilOpCodes.Ldlen);
        il.Add(CilOpCodes.Conv_I4);
        il.Add(CilOpCodes.Blt, top.CreateLabel());

        il.Add(CilOpCodes.Ret);
        il.CalculateOffsets();
    }

    private static void StoreField(CilInstructionCollection il, FieldDefinition field, Action push)
    {
        il.Add(CilOpCodes.Ldarg_0);
        push();
        il.Add(CilOpCodes.Stfld, field);
    }

    /// <summary>Rewrites the routine that makes a band and cloaks the cells read first above the frames.</summary>
    public static void RewriteBand(
        ModuleDefinition target, MethodDefinition made, IMethodDescriptor drawStep, IMethodDescriptor drawFirst,
        ulong seed)
    {
        var cell = target.CorLibTypeFactory.Int64;
        var body = new CilMethodBody { InitializeLocals = true };
        made.CilMethodBody = body;
        var il = body.Instructions;

        var cells = new CilLocalVariable(cell.MakeSzArrayType());
        var step = new CilLocalVariable(target.CorLibTypeFactory.UInt64);
        var first = new CilLocalVariable(target.CorLibTypeFactory.UInt64);
        var at = new CilLocalVariable(target.CorLibTypeFactory.Int32);
        var scratch = new CilLocalVariable(cell);
        var end = new CilLocalVariable(target.CorLibTypeFactory.Int32);
        var resume = new CilLocalVariable(target.CorLibTypeFactory.Int32);
        foreach (var local in (CilLocalVariable[])[cells, step, first, at, scratch, end, resume])
            body.LocalVariables.Add(local);

        var count = FindParameter(made, "c");
        var key = FindParameter(made, "k");
        var ceiling = FindParameter(made, "ceiling");
        var room = FindParameter(made, "room");
        var text = FindParameter(made, "text");

        il.Add(CilOpCodes.Ldarg, count);
        il.Add(CilOpCodes.Newarr, cell.Type);
        il.Add(CilOpCodes.Stloc, cells);

        il.Add(CilOpCodes.Ldarg, key);
        il.Add(CilOpCodes.Call, drawStep);
        il.Add(CilOpCodes.Stloc, step);
        il.Add(CilOpCodes.Ldarg, key);
        il.Add(CilOpCodes.Call, drawFirst);
        il.Add(CilOpCodes.Stloc, first);

        // The first part stops at the smaller of the room and the count.
        var wholeBand = new CilInstruction(CilOpCodes.Nop);
        var endKnown = new CilInstruction(CilOpCodes.Nop);
        il.Add(CilOpCodes.Ldarg, room);
        il.Add(CilOpCodes.Ldarg, count);
        il.Add(CilOpCodes.Conv_I8);
        il.Add(CilOpCodes.Bge, wholeBand.CreateLabel());
        il.Add(CilOpCodes.Ldarg, room);
        il.Add(CilOpCodes.Conv_I4);
        il.Add(CilOpCodes.Stloc, end);
        il.Add(CilOpCodes.Br, endKnown.CreateLabel());
        il.Add(wholeBand);
        il.Add(CilOpCodes.Ldarg, count);
        il.Add(CilOpCodes.Stloc, end);
        il.Add(endKnown);

        // The second part starts at the larger of the text and the end of the first part.
        var afterEnd = new CilInstruction(CilOpCodes.Nop);
        var resumeKnown = new CilInstruction(CilOpCodes.Nop);
        il.Add(CilOpCodes.Ldarg, text);
        il.Add(CilOpCodes.Ldloc, end);
        il.Add(CilOpCodes.Conv_I8);
        il.Add(CilOpCodes.Ble, afterEnd.CreateLabel());
        il.Add(CilOpCodes.Ldarg, text);
        il.Add(CilOpCodes.Conv_I4);
        il.Add(CilOpCodes.Stloc, resume);
        il.Add(CilOpCodes.Br, resumeKnown.CreateLabel());
        il.Add(afterEnd);
        il.Add(CilOpCodes.Ldloc, end);
        il.Add(CilOpCodes.Stloc, resume);
        il.Add(resumeKnown);

        // Addresses below the ceiling are frame cells and are skipped. A state cloaks them in their own band.
        void Cloak(CilLocalVariable from, Action pushStop)
        {
            il.Add(CilOpCodes.Ldloc, from);
            il.Add(CilOpCodes.Stloc, at);

            var test = new CilInstruction(CilOpCodes.Nop);
            var top = new CilInstruction(CilOpCodes.Nop);
            il.Add(CilOpCodes.Br, test.CreateLabel());

            il.Add(top);
            il.Add(CilOpCodes.Ldloc, cells);
            il.Add(CilOpCodes.Ldloc, at);
            CellMaskEmission.Emit(
                il, body, cell, seed,
                () => il.Add(CilOpCodes.Ldarg, key),
                () =>
                {
                    il.Add(CilOpCodes.Ldloc, at);
                    il.Add(CilOpCodes.Conv_I8);
                },
                () => il.Add(CilOpCodes.Ldloc, step),
                () => il.Add(CilOpCodes.Ldloc, first));
            il.Add(CilOpCodes.Stelem_I8);

            il.Add(CilOpCodes.Ldloc, at);
            il.Add(CilOpCodes.Ldc_I4_1);
            il.Add(CilOpCodes.Add);
            il.Add(CilOpCodes.Stloc, at);

            il.Add(test);
            il.Add(CilOpCodes.Ldloc, at);
            pushStop();
            il.Add(CilOpCodes.Blt, top.CreateLabel());
        }

        var fromCeiling = new CilLocalVariable(target.CorLibTypeFactory.Int32);
        body.LocalVariables.Add(fromCeiling);
        il.Add(CilOpCodes.Ldarg, ceiling);
        il.Add(CilOpCodes.Stloc, fromCeiling);

        Cloak(fromCeiling, () => il.Add(CilOpCodes.Ldloc, end));
        Cloak(resume, () => il.Add(CilOpCodes.Ldarg, count));

        il.Add(CilOpCodes.Ldloc, cells);
        il.Add(CilOpCodes.Ret);

        il.CalculateOffsets();
    }

    private static void Load(
        ModuleDefinition target, MethodDefinition load,
        Action pushFrames, Action pushBand, Action pushStep, Action pushFirst, ulong seed)
    {
        var body = new CilMethodBody { InitializeLocals = true };
        load.CilMethodBody = body;
        var il = body.Instructions;

        var scratch = new CilLocalVariable(target.CorLibTypeFactory.Int64);
        body.LocalVariables.Add(scratch);

        void PushAt() => il.Add(CilOpCodes.Ldarg, Address(load));

        BandSelection.Emit(
            il, PushAt, () => Bound(il, pushFrames),
            () => Cell(il, PushAt, pushFrames),
            () => Cell(il, PushAt, pushBand));

        Mask(il, body, target.CorLibTypeFactory.Int64, seed, PushAt,
            () => il.Add(CilOpCodes.Ldarg, KeyOf(load)), pushStep, pushFirst);
        il.Add(CilOpCodes.Xor);
        il.Add(CilOpCodes.Ret);

        il.CalculateOffsets();
    }

    private static void Store(
        ModuleDefinition target, MethodDefinition store,
        Action pushFrames, Action pushBand, Action pushStep, Action pushFirst, ulong seed)
    {
        var body = new CilMethodBody { InitializeLocals = true };
        store.CilMethodBody = body;
        var il = body.Instructions;

        var cell = target.CorLibTypeFactory.Int64;
        var scratch = new CilLocalVariable(cell);
        var masked = new CilLocalVariable(cell);
        body.LocalVariables.Add(scratch);
        body.LocalVariables.Add(masked);

        void PushAt() => il.Add(CilOpCodes.Ldarg, Address(store));

        // Both arms write the same masked value.
        il.Add(CilOpCodes.Ldarg, ValueOf(store));
        Mask(il, body, target.CorLibTypeFactory.Int64, seed, PushAt,
            () => il.Add(CilOpCodes.Ldarg, KeyOf(store)), pushStep, pushFirst);
        il.Add(CilOpCodes.Xor);
        il.Add(CilOpCodes.Stloc, masked);

        BandSelection.Emit(
            il, PushAt, () => Bound(il, pushFrames),
            () => Into(il, PushAt, pushFrames, masked),
            () => Into(il, PushAt, pushBand, masked));

        il.Add(CilOpCodes.Ret);

        il.CalculateOffsets();
    }

    private static void Bound(CilInstructionCollection il, Action pushFrames)
    {
        pushFrames();
        il.Add(CilOpCodes.Ldlen);
        il.Add(CilOpCodes.Conv_I8);
    }

    private static void Cell(CilInstructionCollection il, Action pushAt, Action pushBand)
    {
        pushBand();
        pushAt();
        il.Add(CilOpCodes.Conv_Ovf_I4);
        il.Add(CilOpCodes.Ldelem_I8);
    }

    private static void Into(
        CilInstructionCollection il, Action pushAt, Action pushBand, CilLocalVariable held)
    {
        pushBand();
        pushAt();
        il.Add(CilOpCodes.Conv_Ovf_I4);
        il.Add(CilOpCodes.Ldloc, held);
        il.Add(CilOpCodes.Stelem_I8);
    }

    private static void Mask(
        CilInstructionCollection il, CilMethodBody body, TypeSignature word, ulong seed,
        Action pushAt, Action pushKey, Action pushStep, Action pushFirst)
    {
        CellMaskEmission.Emit(il, body, word, seed, pushKey, pushAt, pushStep, pushFirst);
    }

    private static AsmResolver.DotNet.Collections.Parameter Address(MethodDefinition method)
    {
        return FindParameter(method, "at");
    }

    private static AsmResolver.DotNet.Collections.Parameter KeyOf(MethodDefinition method)
    {
        return FindParameter(method, "k", "key");
    }

    private static AsmResolver.DotNet.Collections.Parameter ValueOf(MethodDefinition method)
    {
        return FindParameter(method, "v");
    }

    private static AsmResolver.DotNet.Collections.Parameter FindParameter(MethodDefinition method, params string[] names)
    {
        foreach (var parameter in method.Parameters)
        foreach (var name in names)
            if (parameter.Name == name)
                return parameter;

        throw new NotSupportedException(
            $"The injected {method.DeclaringType?.Name}.{method.Name} has no parameter named "
            + $"{string.Join(" or ", names)} for its body to be written against.");
    }

    private static Action LoadsField(MethodDefinition method, FieldDefinition band)
    {
        return () =>
        {
            method.CilMethodBody!.Instructions.Add(CilOpCodes.Ldarg_0);
            method.CilMethodBody!.Instructions.Add(CilOpCodes.Ldfld, band);
        };
    }

    private static void Field(MethodDefinition method, FieldDefinition word)
    {
        var il = method.CilMethodBody!.Instructions;
        il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Ldfld, word);
    }

    private static FieldDefinition FieldNamed(TypeDefinition state, string name)
    {
        return state.Fields.FirstOrDefault(field => field.Name == name)
               ?? throw new NotSupportedException(
                   $"The injected {state.Name} has no field named {name} and its cell accessors cannot be written.");
    }
}
