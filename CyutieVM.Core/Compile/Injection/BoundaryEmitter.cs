using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;

namespace CyutieVM.Core.Compile.Injection;

/// <summary>Writes the boundary's own members and the host call dispatch.</summary>
internal static class BoundaryEmitter
{
    /// <summary>Describes each member that has no arithmetic and the field or host call it reaches.</summary>
    internal sealed class Plain
    {
        public required IFieldDescriptor Numbering { get; init; }

        /// <summary>Gets the field holding the framework types a program tests against.</summary>
        public required IFieldDescriptor Types { get; init; }

        public required IFieldDescriptor FramePointer { get; init; }

        /// <summary>Gets the field holding each exception type's raise bit.</summary>
        public required IFieldDescriptor Faults { get; init; }

        public required MethodDefinition ReadsNumbering { get; init; }

        public required MethodDefinition ReadsTypes { get; init; }

        public required MethodDefinition ReadsFramePointer { get; init; }

        public required MethodDefinition BindsTypes { get; init; }

        public required MethodDefinition BindsFaults { get; init; }
    }

    internal sealed class ForwardedMembers
    {
        /// <summary>Gets the field holding the register layout.</summary>
        public required IFieldDescriptor Draw { get; init; }

        public required IFieldDescriptor Numbering { get; init; }

        /// <summary>Gets the member that creates a fresh register band.</summary>
        public required MethodDefinition Fresh { get; init; }

        public required MethodDefinition IsHandle { get; init; }

        public required MethodDefinition HasRun { get; init; }

        public required MethodDefinition WritesRun { get; init; }

        /// <summary>Gets the member that returns the register an argument arrives in.</summary>
        public required MethodDefinition EntryArgument { get; init; }

        public required MethodDefinition Arguments { get; init; }

        public required IMethodDescriptor RegisterCount { get; init; }

        public required IMethodDescriptor NumberingIsHandle { get; init; }

        public required IMethodDescriptor NumberingHasRun { get; init; }

        public required IMethodDescriptor NumberingWritesRun { get; init; }

        public required IMethodDescriptor DrawEntryArgument { get; init; }

        public required IMethodDescriptor Read { get; init; }
    }

    public static void RewriteDispatch(
        ModuleDefinition target,
        MethodDefinition invoke,
        IFieldDescriptor numbering,
        IFieldDescriptor services,
        IFieldDescriptor externals,
        IMethodDescriptor carriesRun,
        IMethodDescriptor arguments,
        IMethodDescriptor firstExternal,
        IMethodDescriptor call)
    {
        var body = new CilMethodBody { InitializeLocals = true };
        invoke.CilMethodBody = body;
        var il = body.Instructions;

        var word = target.CorLibTypeFactory.Int32;
        var slot = new CilLocalVariable(word);

        body.LocalVariables.Add(slot);

        // A host call with a run takes a different path and is refused here.
        var carried = new CilInstruction(CilOpCodes.Nop);
        il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Ldarg_1);
        il.Add(CilOpCodes.Call, carriesRun);
        il.Add(CilOpCodes.Brfalse, new CilInstructionLabel(carried));
        il.Add(CilOpCodes.Ldstr,
            "A host call that takes a run of cells was entered without one. The caller read its memory as an image "
            + "where a band was expected.");
        il.Add(CilOpCodes.Newobj, NotSupportedConstructor(target));
        il.Add(CilOpCodes.Throw);
        il.Add(carried);

        // Indexes below the first external are the runtime's own services. The others are thunks this compile resolved.
        var external = new CilInstruction(CilOpCodes.Nop);
        var chosen = new CilInstruction(CilOpCodes.Nop);

        il.Add(CilOpCodes.Ldarg_1);
        il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Ldfld, numbering);
        il.Add(CilOpCodes.Callvirt, firstExternal);
        il.Add(CilOpCodes.Bge, new CilInstructionLabel(external));

        il.Add(CilOpCodes.Ldarg_1);
        il.Add(CilOpCodes.Stloc, slot);
        il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Ldfld, services);
        il.Add(CilOpCodes.Br, new CilInstructionLabel(chosen));

        il.Add(external);
        il.Add(CilOpCodes.Ldarg_1);
        il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Ldfld, numbering);
        il.Add(CilOpCodes.Callvirt, firstExternal);
        il.Add(CilOpCodes.Sub);
        il.Add(CilOpCodes.Stloc, slot);
        il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Ldfld, externals);

        // The chosen table is on the stack. A slot past its end was never registered.
        il.Add(chosen);
        il.Add(CilOpCodes.Dup);
        il.Add(CilOpCodes.Ldlen);
        il.Add(CilOpCodes.Conv_I4);
        il.Add(CilOpCodes.Ldloc, slot);
        var holds = new CilInstruction(CilOpCodes.Nop);
        il.Add(CilOpCodes.Bgt, new CilInstructionLabel(holds));
        il.Add(CilOpCodes.Pop);
        il.Add(CilOpCodes.Ldstr, "No host call is registered at the index this program named.");
        il.Add(CilOpCodes.Newobj, NotSupportedConstructor(target));
        il.Add(CilOpCodes.Throw);

        il.Add(holds);
        il.Add(CilOpCodes.Ldloc, slot);
        il.Add(CilOpCodes.Ldelem_Ref);

        il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Ldarg_2);
        il.Add(CilOpCodes.Ldarg_3);
        il.Add(CilOpCodes.Call, arguments);
        il.Add(CilOpCodes.Callvirt, call);
        il.Add(CilOpCodes.Ret);

        il.CalculateOffsets();
    }

    public static void RewriteRegisterEncoding(
        ModuleDefinition target,
        MethodDefinition read,
        MethodDefinition write,
        IFieldDescriptor draw,
        IMethodDescriptor holding,
        IMethodDescriptor undoes,
        IMethodDescriptor stepping,
        IMethodDescriptor multiplier)
    {
        Reading(target, read, draw, holding, undoes, stepping);
        Writing(target, write, draw, holding, stepping, multiplier);
    }

    private static void Reading(
        ModuleDefinition target, MethodDefinition read, IFieldDescriptor draw,
        IMethodDescriptor holding, IMethodDescriptor undoes, IMethodDescriptor stepping)
    {
        var body = new CilMethodBody { InitializeLocals = true };
        read.CilMethodBody = body;
        var il = body.Instructions;

        var word = target.CorLibTypeFactory.Int64;
        var held = new CilLocalVariable(word);
        var stored = new CilLocalVariable(word);
        var undoing = new CilLocalVariable(word);
        body.LocalVariables.Add(held);
        body.LocalVariables.Add(stored);
        body.LocalVariables.Add(undoing);

        il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Ldfld, draw);
        il.Add(CilOpCodes.Ldarg_2);
        il.Add(CilOpCodes.Conv_U1);
        il.Add(CilOpCodes.Call, holding);
        il.Add(CilOpCodes.Stloc, held);

        il.Add(CilOpCodes.Ldarg_1);
        il.Add(CilOpCodes.Ldarg_2);
        il.Add(CilOpCodes.Ldelem_I8);
        il.Add(CilOpCodes.Stloc, stored);

        il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Ldfld, draw);
        il.Add(CilOpCodes.Call, undoes);
        il.Add(CilOpCodes.Stloc, undoing);

        var adding = new CilInstruction(CilOpCodes.Ldloc, stored);
        il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Ldfld, draw);
        il.Add(CilOpCodes.Call, stepping);
        il.Add(CilOpCodes.Brfalse, new CilInstructionLabel(adding));

        il.Add(CilOpCodes.Ldloc, stored);
        il.Add(CilOpCodes.Ldloc, held);
        il.Add(CilOpCodes.Add);
        il.Add(CilOpCodes.Ldloc, held);
        il.Add(CilOpCodes.Xor);
        il.Add(CilOpCodes.Ldloc, undoing);
        il.Add(CilOpCodes.Mul);
        il.Add(CilOpCodes.Ret);

        il.Add(adding);
        il.Add(CilOpCodes.Ldloc, held);
        il.Add(CilOpCodes.Xor);
        il.Add(CilOpCodes.Ldloc, held);
        il.Add(CilOpCodes.Sub);
        il.Add(CilOpCodes.Ldloc, undoing);
        il.Add(CilOpCodes.Mul);
        il.Add(CilOpCodes.Ret);

        il.CalculateOffsets();
    }

    private static void Writing(
        ModuleDefinition target, MethodDefinition write, IFieldDescriptor draw,
        IMethodDescriptor holding, IMethodDescriptor stepping, IMethodDescriptor multiplier)
    {
        var body = new CilMethodBody { InitializeLocals = true };
        write.CilMethodBody = body;
        var il = body.Instructions;

        var word = target.CorLibTypeFactory.Int64;
        var held = new CilLocalVariable(word);
        var product = new CilLocalVariable(word);
        body.LocalVariables.Add(held);
        body.LocalVariables.Add(product);

        il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Ldfld, draw);
        il.Add(CilOpCodes.Ldarg_2);
        il.Add(CilOpCodes.Conv_U1);
        il.Add(CilOpCodes.Call, holding);
        il.Add(CilOpCodes.Stloc, held);

        il.Add(CilOpCodes.Ldarg_3);
        il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Ldfld, draw);
        il.Add(CilOpCodes.Call, multiplier);
        il.Add(CilOpCodes.Mul);
        il.Add(CilOpCodes.Stloc, product);

        var adding = new CilInstruction(CilOpCodes.Ldarg_1);
        il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Ldfld, draw);
        il.Add(CilOpCodes.Call, stepping);
        il.Add(CilOpCodes.Brfalse, new CilInstructionLabel(adding));

        il.Add(CilOpCodes.Ldarg_1);
        il.Add(CilOpCodes.Ldarg_2);
        il.Add(CilOpCodes.Ldloc, product);
        il.Add(CilOpCodes.Ldloc, held);
        il.Add(CilOpCodes.Xor);
        il.Add(CilOpCodes.Ldloc, held);
        il.Add(CilOpCodes.Sub);
        il.Add(CilOpCodes.Stelem_I8);
        il.Add(CilOpCodes.Ret);

        il.Add(adding);
        il.Add(CilOpCodes.Ldarg_2);
        il.Add(CilOpCodes.Ldloc, product);
        il.Add(CilOpCodes.Ldloc, held);
        il.Add(CilOpCodes.Add);
        il.Add(CilOpCodes.Ldloc, held);
        il.Add(CilOpCodes.Xor);
        il.Add(CilOpCodes.Stelem_I8);
        il.Add(CilOpCodes.Ret);

        il.CalculateOffsets();
    }

    public static void RewriteForwarded(ModuleDefinition target, ForwardedMembers requested)
    {
        Forwarding(requested.Fresh, requested.Draw, requested.RegisterCount, after: il =>
            il.Add(CilOpCodes.Newarr, target.CorLibTypeFactory.Int64.Type));

        Forwarding(requested.IsHandle, requested.Numbering, requested.NumberingIsHandle, takesOne: true);
        Forwarding(requested.HasRun, requested.Numbering, requested.NumberingHasRun, takesOne: true);
        Forwarding(requested.WritesRun, requested.Numbering, requested.NumberingWritesRun, takesOne: true);
        Forwarding(requested.EntryArgument, requested.Draw, requested.DrawEntryArgument, takesOne: true);

        Decoding(target, requested.Arguments, requested.Read);
    }

    private static void Forwarding(
        MethodDefinition member, IFieldDescriptor held, IMethodDescriptor asks,
        bool takesOne = false, Action<CilInstructionCollection>? after = null)
    {
        var body = new CilMethodBody { InitializeLocals = true };
        member.CilMethodBody = body;
        var il = body.Instructions;

        il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Ldfld, held);
        if (takesOne) il.Add(CilOpCodes.Ldarg_1);
        il.Add(CilOpCodes.Call, asks);
        after?.Invoke(il);
        il.Add(CilOpCodes.Ret);

        il.CalculateOffsets();
    }

    private static void Decoding(ModuleDefinition target, MethodDefinition arguments, IMethodDescriptor read)
    {
        var body = new CilMethodBody { InitializeLocals = true };
        arguments.CilMethodBody = body;
        var il = body.Instructions;

        var count = target.CorLibTypeFactory.Int32;
        var width = new CilLocalVariable(count);
        var at = new CilLocalVariable(count);
        var decoded = new CilLocalVariable(target.CorLibTypeFactory.Int64.MakeSzArrayType());
        body.LocalVariables.Add(width);
        body.LocalVariables.Add(at);
        body.LocalVariables.Add(decoded);

        il.Add(CilOpCodes.Ldarg_1);
        il.Add(CilOpCodes.Ldlen);
        il.Add(CilOpCodes.Conv_I4);
        il.Add(CilOpCodes.Ldarg_2);
        il.Add(CilOpCodes.Sub);
        il.Add(CilOpCodes.Stloc, width);

        // A base past the end of the file is a host call with no run. The length is clamped to zero.
        var sized = new CilInstruction(CilOpCodes.Ldloc, width);
        il.Add(CilOpCodes.Ldloc, width);
        il.Add(CilOpCodes.Ldc_I4_0);
        il.Add(CilOpCodes.Bge, new CilInstructionLabel(sized));
        il.Add(CilOpCodes.Ldc_I4_0);
        il.Add(CilOpCodes.Stloc, width);

        il.Add(sized);
        il.Add(CilOpCodes.Newarr, target.CorLibTypeFactory.Int64.Type);
        il.Add(CilOpCodes.Stloc, decoded);
        il.Add(CilOpCodes.Ldc_I4_0);
        il.Add(CilOpCodes.Stloc, at);

        var again = new CilInstruction(CilOpCodes.Ldloc, at);
        var done = new CilInstruction(CilOpCodes.Ldloc, decoded);
        il.Add(again);
        il.Add(CilOpCodes.Ldloc, width);
        il.Add(CilOpCodes.Bge, new CilInstructionLabel(done));

        il.Add(CilOpCodes.Ldloc, decoded);
        il.Add(CilOpCodes.Ldloc, at);
        il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Ldarg_1);
        il.Add(CilOpCodes.Ldarg_2);
        il.Add(CilOpCodes.Ldloc, at);
        il.Add(CilOpCodes.Add);
        il.Add(CilOpCodes.Call, read);
        il.Add(CilOpCodes.Stelem_I8);

        il.Add(CilOpCodes.Ldloc, at);
        il.Add(CilOpCodes.Ldc_I4_1);
        il.Add(CilOpCodes.Add);
        il.Add(CilOpCodes.Stloc, at);
        il.Add(CilOpCodes.Br, new CilInstructionLabel(again));

        il.Add(done);
        il.Add(CilOpCodes.Ret);

        il.CalculateOffsets();
    }

    public static void RewritePlain(Plain plain)
    {
        EmitFieldGetter(plain.ReadsNumbering, plain.Numbering);
        EmitFieldGetter(plain.ReadsTypes, plain.Types);
        EmitFieldGetter(plain.ReadsFramePointer, plain.FramePointer);

        Binding(plain.BindsTypes, plain.Types);
        Binding(plain.BindsFaults, plain.Faults);
    }

    private static void EmitFieldGetter(MethodDefinition reader, IFieldDescriptor held)
    {
        var body = new CilMethodBody();
        reader.CilMethodBody = body;
        var il = body.Instructions;

        il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Ldfld, held);
        il.Add(CilOpCodes.Ret);

        il.CalculateOffsets();
    }

    private static void Binding(MethodDefinition binder, IFieldDescriptor held)
    {
        var body = new CilMethodBody();
        binder.CilMethodBody = body;
        var il = body.Instructions;

        il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Ldarg_1);
        il.Add(CilOpCodes.Stfld, held);
        il.Add(CilOpCodes.Ret);

        il.CalculateOffsets();
    }

    private static IMethodDescriptor NotSupportedConstructor(ModuleDefinition module)
    {
        return module.DefaultImporter.ImportMethod(
            typeof(NotSupportedException).GetConstructor([typeof(string)])!);
    }
}
