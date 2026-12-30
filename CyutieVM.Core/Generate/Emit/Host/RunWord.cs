using System.Buffers.Binary;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;

namespace CyutieVM.Core.Generate.Emit.Host;

/// <summary>Defines the host call that returns the random value chosen once per run of an artifact.</summary>
internal static class RunWord
{
    public const string Named = "run-word";

    private const string Purpose = "run-word/v1";

    private const int LeastShift = 27;

    private const int Shifts = 11;

    private delegate void Source(CilMethodBody body, CilInstructionCollection il, ReferenceImporter importer);

    /// <summary>The sources a level can also ask. None of them uses a struct.</summary>
    private static readonly Source[] Plain =
    [
        (_, il, importer) =>
            il.Add(CilOpCodes.Call, importer.ImportMethod(Method(typeof(Stopwatch), nameof(Stopwatch.GetTimestamp)))),
        (_, il, importer) =>
            il.Add(CilOpCodes.Call, importer.ImportMethod(
                Getter(typeof(Environment), nameof(Environment.TickCount64)))),
        AddObject,
        (_, il, importer) =>
        {
            il.Add(CilOpCodes.Call, importer.ImportMethod(
                Getter(typeof(Environment), nameof(Environment.CurrentManagedThreadId))));
            il.Add(CilOpCodes.Conv_I8);
            il.Add(CilOpCodes.Ldc_I4, 32);
            il.Add(CilOpCodes.Shl);
            il.Add(CilOpCodes.Call, importer.ImportMethod(Getter(typeof(Environment), nameof(Environment.ProcessId))));
            il.Add(CilOpCodes.Conv_U8);
            il.Add(CilOpCodes.Or);
        }
    ];

    /// <summary>The sources asked only by the engine that the runtime runs.</summary>
    private static readonly Source[] Further =
    [
        (body, il, importer) =>
        {
            var now = Declare(body, importer.ImportTypeSignature(typeof(DateTime)));
            il.Add(CilOpCodes.Call, importer.ImportMethod(Getter(typeof(DateTime), nameof(DateTime.UtcNow))));
            il.Add(CilOpCodes.Stloc, now);
            il.Add(CilOpCodes.Ldloca, now);
            il.Add(CilOpCodes.Call, importer.ImportMethod(Getter(typeof(DateTime), nameof(DateTime.Ticks))));
        },
        (body, il, importer) =>
        {
            var drawn = Declare(body, importer.ImportTypeSignature(typeof(Guid)));
            il.Add(CilOpCodes.Call, importer.ImportMethod(Method(typeof(Guid), nameof(Guid.NewGuid))));
            il.Add(CilOpCodes.Stloc, drawn);
            il.Add(CilOpCodes.Ldloca, drawn);
            il.Add(CilOpCodes.Call, importer.ImportMethod(Method(typeof(Guid), nameof(Guid.GetHashCode))));
            il.Add(CilOpCodes.Conv_I8);
        },

        // The runtime hashes text under a key that is random in every process.
        (_, il, importer) =>
        {
            il.Add(CilOpCodes.Ldsfld, importer.ImportField(typeof(string).GetField(nameof(string.Empty))!));
            il.Add(CilOpCodes.Callvirt, importer.ImportMethod(Method(typeof(string), nameof(string.GetHashCode))));
            il.Add(CilOpCodes.Conv_I8);
        }
    ];

    public static ApiMethod Shaped { get; } = new(Named, true, WordMasks.Word, []);

    public static ApiMethod Declare(IEngineTarget target)
    {
        return target.DeclareHostCall(Named, Shaped.Result, Shaped.Parameters);
    }

    /// <summary>Writes the method that creates and stores the run's value and supplies it as the host call.</summary>
    public static void SupplyTo(IlTarget target, KeySchedule keys, RunWordProof? proof)
    {
        var holder = target.Holder;
        var module = holder.DeclaringModule
                     ?? throw new EmissionException("This target's holder belongs to no module.");
        var corlib = module.CorLibTypeFactory;
        var importer = module.DefaultImporter;

        var kept = new FieldDefinition(target.NextName(), EngineAccess.Field, corlib.Int64);
        holder.Fields.Add(kept);

        var side = new MethodDefinition(
            target.NextName(), EngineAccess.Member, MethodSignature.CreateStatic(corlib.UInt64));
        holder.Methods.Add(side);

        var body = new CilMethodBody { InitializeLocals = true };
        side.CilMethodBody = body;
        var chosen = Declare(body, corlib.Int64);

        var il = body.Instructions;
        var end = new CilInstruction(CilOpCodes.Ret);
        il.Add(CilOpCodes.Volatile);
        il.Add(CilOpCodes.Ldsfld, kept);
        il.Add(CilOpCodes.Dup);
        il.Add(CilOpCodes.Brtrue, new CilInstructionLabel(end));
        il.Add(CilOpCodes.Pop);

        // The address of a local is where the thread's stack is.
        Source[] sources =
        [
            .. Plain, .. target.RunByClr ? Further : [],
            (_, code, _) =>
            {
                code.Add(CilOpCodes.Ldloca, chosen);
                code.Add(CilOpCodes.Conv_U);
                code.Add(CilOpCodes.Conv_U8);
            }
        ];
        var drawn = new Random(BinaryPrimitives.ReadInt32LittleEndian(keys.Subkey(Purpose, sizeof(int))));
        drawn.Shuffle(sources);
        for (var at = 0; at < sources.Length; at++)
        {
            sources[at](body, il, importer);
            if (at > 0) il.Add(CilOpCodes.Xor);
            Spread(il, drawn);
        }

        il.Add(CilOpCodes.Ldc_I4_1);
        il.Add(CilOpCodes.Conv_I8);
        il.Add(CilOpCodes.Or);
        il.Add(CilOpCodes.Stloc, chosen);

        // The first value stored wins. A thread that loses the exchange reads the stored value.
        il.Add(CilOpCodes.Ldsflda, proof?.Chosen ?? kept);
        il.Add(CilOpCodes.Ldloc, chosen);
        il.Add(CilOpCodes.Ldc_I4_0);
        il.Add(CilOpCodes.Conv_I8);
        il.Add(CilOpCodes.Call, importer.ImportMethod(
            typeof(Interlocked).GetMethod(
                nameof(Interlocked.CompareExchange), [typeof(long).MakeByRefType(), typeof(long), typeof(long)])
            ?? throw new EmissionException("The host has no Interlocked.CompareExchange for long.")));
        il.Add(CilOpCodes.Pop);

        // The value is published last. Whoever sees it also sees what it is checked against.
        if (proof is not null)
        {
            il.Add(CilOpCodes.Ldsfld, proof.Chosen);
            il.Add(CilOpCodes.Stloc, chosen);
            il.AddRange(proof.Store(body, chosen));
            il.Add(CilOpCodes.Ldloc, chosen);
            il.Add(CilOpCodes.Volatile);
            il.Add(CilOpCodes.Stsfld, kept);
            proof.Supplies = side;
        }

        il.Add(CilOpCodes.Volatile);
        il.Add(CilOpCodes.Ldsfld, kept);
        il.Add(end);

        target.Supply(Named, side);
    }

    // Mixes in an object's hash and its address.
    private static void AddObject(CilMethodBody body, CilInstructionCollection il, ReferenceImporter importer)
    {
        var fresh = Declare(body, body.Owner!.DeclaringModule!.CorLibTypeFactory.Object);
        il.Add(CilOpCodes.Newobj, importer.ImportMethod(typeof(object).GetConstructor(Type.EmptyTypes)!));
        il.Add(CilOpCodes.Dup);
        il.Add(CilOpCodes.Stloc, fresh);
        il.Add(CilOpCodes.Call, importer.ImportMethod(
            typeof(RuntimeHelpers).GetMethod(nameof(RuntimeHelpers.GetHashCode), [typeof(object)])
            ?? throw new EmissionException("The host has no RuntimeHelpers.GetHashCode method.")));
        il.Add(CilOpCodes.Conv_I8);
        il.Add(CilOpCodes.Ldloca, fresh);
        il.Add(CilOpCodes.Ldind_I);
        il.Add(CilOpCodes.Conv_U8);
        il.Add(CilOpCodes.Ldc_I4, 32);
        il.Add(CilOpCodes.Shl);
        il.Add(CilOpCodes.Xor);
    }

    private static void Spread(CilInstructionCollection il, Random drawn)
    {
        il.Add(CilOpCodes.Ldc_I8, drawn.NextInt64(long.MinValue, long.MaxValue) | 1L);
        il.Add(CilOpCodes.Mul);
        il.Add(CilOpCodes.Dup);
        il.Add(CilOpCodes.Ldc_I4, LeastShift + drawn.Next(Shifts));
        il.Add(CilOpCodes.Shr_Un);
        il.Add(CilOpCodes.Xor);
    }

    private static CilLocalVariable Declare(CilMethodBody body, TypeSignature type)
    {
        var local = new CilLocalVariable(type);
        body.LocalVariables.Add(local);

        return local;
    }

    private static System.Reflection.MethodInfo Method(Type type, string name)
    {
        return type.GetMethod(name, Type.EmptyTypes)
               ?? throw new EmissionException($"The host has no {name} on {type.Name}.");
    }

    private static System.Reflection.MethodInfo Getter(Type type, string name)
    {
        return type.GetProperty(name)?.GetMethod
               ?? throw new EmissionException($"The host has no {name} on {type.Name}.");
    }
}
