using System.Runtime.CompilerServices;
using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Compile.Shaping.Engine;

namespace CyutieVM.Core.Compile;

/// <summary>Writes the threads that compile the routines of a program while it starts.</summary>
internal sealed class AheadCompiler
{
    private const int MostThreads = 4;

    private const int RoutinesInPart = 16;

    private const int StackBytes = 16 << 20;

    /// <summary>Routines with fewer instructions than this are inlined into their callers.</summary>
    private const int LeastInstructions = 12;

    /// <summary>The number of names used by the members beside the parts.</summary>
    private const int OtherNames = 3;

    private readonly ModuleDefinition _module;
    private readonly TypeDefinition _holder;
    private readonly ReferenceImporter _importer;

    private AheadCompiler(ModuleDefinition module, TypeDefinition holder)
    {
        _module = module;
        _holder = holder;
        _importer = module.DefaultImporter;
    }

    /// <summary>
    ///     Returns the method that starts the threads or <c>null</c> when there is too little to compile.
    /// </summary>
    public static MethodDefinition? Write(MethodDefinition entry, KeySchedule keys, InjectedNameStyle style)
    {
        var holder = entry.DeclaringType
                     ?? throw new ArgumentException("The entry is declared on no type.", nameof(entry));
        var module = holder.DeclaringModule
                     ?? throw new ArgumentException("The entry belongs to no module.", nameof(entry));

        var parts = Reached(entry).Chunk(RoutinesInPart).ToList();
        if (parts.Count <= MostThreads) return null;

        var names = RuntimeRenamer.DrawEmittedNames(keys, parts.Count + OtherNames, "ahead-compiler", style);
        var writer = new AheadCompiler(module, holder);
        var next = new FieldDefinition(
            names[0], FieldAttributes.Private | FieldAttributes.Static, module.CorLibTypeFactory.Int32);
        holder.Fields.Add(next);

        var written = parts.Select((part, at) => writer.WritePart(names[at + OtherNames], part)).ToList();

        return writer.WriteStart(names[1], writer.WriteWork(names[2], next, written));
    }

    // The routines a program calls first come first.
    private static List<MethodDefinition> Reached(MethodDefinition entry)
    {
        HashSet<MethodDefinition> seen = [entry];
        Queue<MethodDefinition> pending = new([entry]);
        List<MethodDefinition> reached = [];
        while (pending.TryDequeue(out var method))
        {
            var code = method.CilMethodBody!.Instructions;
            if (code.Count >= LeastInstructions && IsNamed(method)) reached.Add(method);

            foreach (var instruction in code)
                if (instruction.Operand is MethodDefinition { CilMethodBody: not null } called && seen.Add(called))
                    pending.Enqueue(called);
        }

        return reached;
    }

    // A handle to a method of a generic type does not say which types to compile it for.
    private static bool IsNamed(MethodDefinition method)
    {
        for (var type = method.DeclaringType; type is not null; type = type.DeclaringType)
            if (type.GenericParameters.Count > 0)
                return false;

        return method.GenericParameters.Count == 0 && !method.IsConstructor;
    }

    private MethodDefinition WritePart(string name, IReadOnlyList<MethodDefinition> routines)
    {
        var part = Declare(name);
        var il = part.CilMethodBody!.Instructions;
        var prepares = Import(
            typeof(RuntimeHelpers), nameof(RuntimeHelpers.PrepareMethod), typeof(RuntimeMethodHandle));
        foreach (var routine in routines)
        {
            il.Add(CilOpCodes.Ldtoken, routine);
            il.Add(CilOpCodes.Call, prepares);
        }

        il.Add(CilOpCodes.Ret);

        return part;
    }

    // Each thread takes the next part until none is left.
    private MethodDefinition WriteWork(string name, FieldDefinition next, IReadOnlyList<MethodDefinition> parts)
    {
        var work = Declare(name);
        var body = work.CilMethodBody!;
        var at = new CilLocalVariable(_module.CorLibTypeFactory.Int32);
        body.LocalVariables.Add(at);

        var il = body.Instructions;
        var take = il.Add(CilOpCodes.Ldsflda, next);
        il.Add(
            CilOpCodes.Call,
            Import(typeof(Interlocked), nameof(Interlocked.Increment), typeof(int).MakeByRefType()));
        il.Add(CilOpCodes.Stloc, at);

        var done = new CilInstruction(CilOpCodes.Ret);
        il.Add(CilOpCodes.Ldloc, at);
        il.Add(CilOpCodes.Ldc_I4, parts.Count);
        il.Add(CilOpCodes.Bgt, new CilInstructionLabel(done));

        // The program never calls a routine that the runtime cannot compile.
        var calls = parts.Select(part => new CilInstruction(CilOpCodes.Call, part)).ToList();
        var start = il.Add(CilOpCodes.Ldloc, at);
        il.Add(CilOpCodes.Ldc_I4_1);
        il.Add(CilOpCodes.Sub);
        il.Add(CilOpCodes.Switch, calls.Select(call => (ICilLabel)new CilInstructionLabel(call)).ToList());
        il.Add(CilOpCodes.Leave, new CilInstructionLabel(take));
        foreach (var call in calls)
        {
            il.Add(call);
            il.Add(CilOpCodes.Leave, new CilInstructionLabel(take));
        }

        Catch(body, start, take);
        il.Add(done);

        return work;
    }

    private MethodDefinition WriteStart(string name, MethodDefinition work)
    {
        var starts = Declare(name);
        var body = starts.CilMethodBody!;
        var left = new CilLocalVariable(_module.CorLibTypeFactory.Int32);
        body.LocalVariables.Add(left);

        var il = body.Instructions;
        var done = new CilInstruction(CilOpCodes.Ret);
        var start = il.Add(CilOpCodes.Call, Import(typeof(Environment), $"get_{nameof(Environment.ProcessorCount)}"));
        il.Add(CilOpCodes.Ldc_I4_1);
        il.Add(CilOpCodes.Sub);
        il.Add(CilOpCodes.Ldc_I4, MostThreads);
        il.Add(CilOpCodes.Call, Import(typeof(Math), nameof(Math.Min), typeof(int), typeof(int)));
        il.Add(CilOpCodes.Stloc, left);

        var test = new CilInstruction(CilOpCodes.Ldloc, left);
        il.Add(CilOpCodes.Br, new CilInstructionLabel(test));

        var again = il.Add(CilOpCodes.Ldnull);
        il.Add(CilOpCodes.Ldftn, work);
        il.Add(CilOpCodes.Newobj, Constructor(typeof(ThreadStart), typeof(object), typeof(nint)));
        il.Add(CilOpCodes.Ldc_I4, StackBytes);
        il.Add(CilOpCodes.Newobj, Constructor(typeof(Thread), typeof(ThreadStart), typeof(int)));
        il.Add(CilOpCodes.Dup);

        il.Add(CilOpCodes.Ldc_I4_1);
        il.Add(CilOpCodes.Callvirt, Import(typeof(Thread), $"set_{nameof(Thread.IsBackground)}", typeof(bool)));
        il.Add(CilOpCodes.Callvirt, Import(typeof(Thread), nameof(Thread.Start)));
        il.Add(CilOpCodes.Ldloc, left);
        il.Add(CilOpCodes.Ldc_I4_1);
        il.Add(CilOpCodes.Sub);
        il.Add(CilOpCodes.Stloc, left);
        il.Add(test);
        il.Add(CilOpCodes.Ldc_I4_0);
        il.Add(CilOpCodes.Bgt, new CilInstructionLabel(again));
        il.Add(CilOpCodes.Leave, new CilInstructionLabel(done));

        // Failing to start a thread is not an error.
        Catch(body, start, done);
        il.Add(done);

        return starts;
    }

    private void Catch(CilMethodBody body, CilInstruction start, CilInstruction next)
    {
        var il = body.Instructions;
        var handler = il.Add(CilOpCodes.Pop);
        il.Add(CilOpCodes.Leave, new CilInstructionLabel(next));
        var end = il.Add(CilOpCodes.Nop);
        body.ExceptionHandlers.Add(new CilExceptionHandler
        {
            HandlerType = CilExceptionHandlerType.Exception,
            ExceptionType = _module.CorLibTypeFactory.Object.Type,
            TryStart = new CilInstructionLabel(start),
            TryEnd = new CilInstructionLabel(handler),
            HandlerStart = new CilInstructionLabel(handler),
            HandlerEnd = new CilInstructionLabel(end)
        });
    }

    private MethodDefinition Declare(string name)
    {
        var method = new MethodDefinition(
            name,
            MethodAttributes.Private | MethodAttributes.Static | MethodAttributes.HideBySig,
            MethodSignature.CreateStatic(_module.CorLibTypeFactory.Void))
        {
            CilMethodBody = new CilMethodBody { InitializeLocals = true }
        };
        _holder.Methods.Add(method);

        return method;
    }

    private IMethodDescriptor Import(Type type, string name, params Type[] parameters)
    {
        return _importer.ImportMethod(
            type.GetMethod(name, parameters)
            ?? throw new NotSupportedException($"The host has no member '{name}' of {type.FullName}."));
    }

    private IMethodDescriptor Constructor(Type type, params Type[] parameters)
    {
        return _importer.ImportMethod(
            type.GetConstructor(parameters)
            ?? throw new NotSupportedException($"The host has no such constructor of {type.FullName}."));
    }
}
