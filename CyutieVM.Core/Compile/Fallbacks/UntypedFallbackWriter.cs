using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Compile.Calls;
using CyutieVM.Core.Compile.Injection;
using CyutieVM.Core.Compile.Layout;
using CyutieVM.Core.Compile.Shaping.Blocks;
using CyutieVM.Core.Compile.Shaping.Engine;
using CyutieVM.Core.Crypto.Primitives;
using CyutieVM.Core.EGraph;
using CyutieVM.Core.EGraph.Extensions;
using CyutieVM.Core.EGraph.Extraction;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Front.Cil.Extensions;
using CyutieVM.Core.Front.ControlFlow;
using CyutieVM.Core.Front.Metadata.Extensions;
using CyutieVM.Core.Front.Ssa;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Select;
using CyutieVM.Core.Select.Cil;
using CyutieVM.Core.Select.Lowering;
using CyutieVM.Core.Select.Sets;
using CyutieVM.Core.Vm;
using MethodAttributes = AsmResolver.PE.DotNet.Metadata.Tables.MethodAttributes;

namespace CyutieVM.Core.Compile.Fallbacks;

internal static class UntypedFallbackWriter
{
    private static readonly MemoryMap CallGeometry = MemoryMap.Canonical;

    public static UntypedFallbackSelection Select(
        ModuleDefinition module,
        IReadOnlyList<MethodDefinition> fallbacks,
        CompileOptions options,
        int firstIndex,
        ElementLayout elements,
        IReadOnlySet<MethodDefinition>? preserved = null,
        ExternalResolver? externals = null)
    {
        // The eraser has already run. Every method that still has a body ships and a call to it is a host call.
        var outbound = new HashSet<MethodDefinition>(ReferenceEqualityComparer.Instance);
        foreach (var type in module.GetAllTypes())
        foreach (var candidate in type.Methods)
            if (candidate.CilMethodBody is { Instructions.Count: > 0 })
                outbound.Add(candidate);

        List<UntypedFallbackPlan> plans = [];
        var index = firstIndex;
        foreach (var method in fallbacks)
        {
            // The trial uses its own table. Registering in the artifact's table would create a thunk for a
            // body that may not ship.
            var trial = new ExternalResolver(options.Boundary);
            if (Consider(module, method, options, index, elements, outbound, trial) is not { } plan) continue;

            if (plan.NeedsHostCall)
            {
                // A body that calls the host can be written only if the blob is its sole caller. It is lowered again
                // against the artifact's call table. A compile may have no such table.
                var settled = HasOtherCaller(module, method, preserved) || externals is null
                    ? null
                    : Consider(module, method, options, index, elements, outbound, externals);
                if (settled is null)
                {
                    Restore(method);
                    continue;
                }

                plan = settled;
            }

            plans.Add(plan);
            index++;
        }

        return new UntypedFallbackSelection(plans);
    }

    public static void Write(
        ModuleDefinition module,
        UntypedFallbackSelection selection,
        CompileOptions options,
        InjectedRuntime runtime)
    {
        var innerNames = RuntimeRenamer.DrawEmittedNames(
            options.Keys, selection.Plans.Count, "written", options.NameStyle);
        var innerCounter = 0;
        foreach (var plan in selection.Plans)
        {
            var faults = plan.NeedsFaults
                ? new MachineFaults(runtime.Raise ?? throw new NotSupportedException(
                    $"{plan.Method.FullName} needs fault checks but this compile injected no raise method for them."))
                : null;

            try
            {
                var key = BandKey(options, plan.Index);
                var memory = plan.NeedsMemory ? Bands(plan, runtime) : null;
                var hostCalls = plan.NeedsHostCall ? Boundary(plan, runtime) : null;

                Install(module, plan.Method, CilMethodWriter.Write(
                        plan.Lowered, module, Extraction(options, plan.Index),
                        plan.Method.Parameters.Count, memory, faults, hostCalls),
                    memory is null ? null : runtime, key, hostCalls is not null,
                    innerNames[innerCounter++], CallGeometry);
            }
            catch (Exception raised) when (raised is UnsupportedIlException or NotSupportedException
                                               or InvalidOperationException or IndexOutOfRangeException)
            {
                Restore(plan.Method);
            }
        }
    }

    private static bool HasOtherCaller(
        ModuleDefinition module, MethodDefinition method, IReadOnlySet<MethodDefinition>? preserved)
    {
        if (method.IsVirtual || preserved?.Contains(method) == true
                             || ReferenceEquals(module.ManagedEntryPointMethod, method))
            return true;

        foreach (var type in module.GetAllTypes())
        foreach (var candidate in type.Methods)
        {
            if (ReferenceEquals(candidate, method)) continue;
            if (candidate.CilMethodBody is not { } body) continue;

            if (body.Instructions.Any(instruction => ReferenceEquals(instruction.Operand, method)))
                return true;
        }

        return false;
    }

    private static UntypedFallbackPlan? Consider(
        ModuleDefinition module, MethodDefinition method, CompileOptions options, int index, ElementLayout elements,
        IReadOnlySet<MethodDefinition> outbound, ExternalResolver externals)
    {
        if (method.CilMethodBody is { ExceptionHandlers.Count: > 0 } || !CanWrite(method)) return null;

        try
        {
            var cfg = EchoCfg.Build(method);
            var ssa = SsaBuilder.Build(cfg);

            var shaping = BlockShaping.For(options, encodesConstants: true);
            var written = TargetEngine.Runtime(options.Seed);
            var context = new CompileContext
            {
                OutboundInternalCallees = outbound,
                Externals = externals,

                // An untyped body is priced against the written runtime and places no static fields.
                Registers = options.Registers,
                Memory = CallGeometry,
                Boundary = options.Boundary,
                Statics = StaticLayout.Empty,
                Engine = written,
                Geometry = written.GeometryOf(StaticLayout.Empty, null),

                Elements = elements
            };
            var codes = new Dictionary<Block, BlockCode>();
            foreach (var block in cfg.Blocks)
            {
                var code = BlockLowerer.Lower(block, ssa, context);
                shaping.Shape(code.Graph, index);
                codes[block] = code;
            }

            // The runtime members are not injected yet. The method itself is used in their place.
            var lowered = new LoweredMethod(cfg, ssa, codes, cfg.Blocks);
            var trial = CilMethodWriter.Write(
                lowered, module, Extraction(options, index), method.Parameters.Count,
                FakeMemory(method), new MachineFaults(method), FakeCalls(method));

            var reached = trial.Instructions.Any(written => ReferenceEquals(written.Operand, method));

            return new UntypedFallbackPlan(method, lowered, index, reached, Addresses(lowered), CallsHost(lowered));
        }
        catch (Exception raised) when (raised is UnsupportedIlException or NotSupportedException
                                           or InvalidOperationException or IndexOutOfRangeException)
        {
            Restore(method);

            return null;
        }
    }

    private static MachineMemory FakeMemory(MethodDefinition method)
    {
        return new MachineMemory(
            [new CilInstruction(CilOpCodes.Ldnull)],
            [new CilInstruction(CilOpCodes.Ldnull)],
            [new CilInstruction(CilOpCodes.Ldc_I8, 0L)],
            [new CilInstruction(CilOpCodes.Ldc_I8, 0L)],
            method,
            method);
    }

    private static MachineHostCalls FakeCalls(MethodDefinition method)
    {
        return new MachineHostCalls([new CilInstruction(CilOpCodes.Ldnull)], method);
    }

    private static bool CallsHost(LoweredMethod lowered)
    {
        return ContainsAny(lowered, ENodeOp.Syscall);
    }

    private static bool Addresses(LoweredMethod lowered)
    {
        foreach (var (_, code) in lowered.BlockCodes)
        foreach (var (_, nodes) in code.Graph.Classes())
        foreach (var node in nodes)
            if (node.Op.ReachesMemory())
                return true;

        return false;
    }

    private static bool ContainsAny(LoweredMethod lowered, params ENodeOp[] wanted)
    {
        foreach (var (_, code) in lowered.BlockCodes)
        foreach (var (_, nodes) in code.Graph.Classes())
        foreach (var node in nodes)
            if (Array.IndexOf(wanted, node.Op) >= 0)
                return true;

        return false;
    }

    private static void Restore(MethodDefinition method)
    {
        var body = method.CilMethodBody!;
        body.Instructions.CalculateOffsets();
        body.Instructions.OptimizeMacros();
    }

    private static Extractor Extraction(CompileOptions options, int index)
    {
        return new Extractor(
            EncodingCostModel.ForOtherProgram(TargetEngine.Runtime(options.Seed).Prices),
            options.Extraction,
            options.HardeningFor(index));
    }

    public static bool CanWrite(MethodDefinition method)
    {
        if (method.CilMethodBody is not { } body || body.Instructions.Count == 0) return false;
        if (!method.IsStatic || method.IsConstructor) return false;
        if (method.GenericParameters.Count > 0) return false;
        if (method.DeclaringType is not { } type || type.GenericParameters.Count > 0) return false;
        if (method.Signature is not { } signature) return false;
        if (!signature.ReturnType.IsVoid() && !Word(signature.ReturnType))
            return false;

        foreach (var parameter in signature.ParameterTypes)
            if (!Word(parameter))
                return false;

        return true;
    }

    private static bool Word(TypeSignature type)
    {
        return type.ElementType is ElementType.Boolean or ElementType.Char or ElementType.I1
            or ElementType.U1 or ElementType.I2 or ElementType.U2 or ElementType.I4 or ElementType.U4
            or ElementType.I8 or ElementType.U8;
    }

    private static MachineMemory Bands(UntypedFallbackPlan plan, InjectedRuntime runtime)
    {
        if (runtime.Peek is not { } peek || runtime.Poke is not { } poke)
            throw new NotSupportedException(
                $"{plan.Method.FullName} addresses memory but this compile injected no peek and poke methods for it.");

        var words = plan.Method.Parameters.Count;

        return new MachineMemory(
            [new CilInstruction(CilOpCodes.Ldarg, words)],
            [new CilInstruction(CilOpCodes.Ldarg, words + 1)],
            [new CilInstruction(CilOpCodes.Ldarg, words + 2)],
            [new CilInstruction(CilOpCodes.Ldarg, words + 3)],
            peek,
            poke);
    }

    private static MachineHostCalls Boundary(UntypedFallbackPlan plan, InjectedRuntime runtime)
    {
        if (runtime.CrossWords is not { } cross)
            throw new NotSupportedException(
                $"{plan.Method.FullName} makes host calls but this compile injected no host call method for them.");

        // This argument follows the four memory arguments. A body that makes host calls always has them.
        return new MachineHostCalls(
            [new CilInstruction(CilOpCodes.Ldarg, plan.Method.Parameters.Count + 4)],
            cross);
    }

    private static ulong BandKey(CompileOptions options, int index)
    {
        return SeededRandom.Hash(options.Keys.DiversificationSeed, (ulong)index);
    }

    private static void Install(
        ModuleDefinition module, MethodDefinition method, WrittenMethod form,
        InjectedRuntime? served, ulong key, bool hostCall, string name, MemoryMap geometry)
    {
        var type = method.DeclaringType!;
        var corlib = module.CorLibTypeFactory;
        var signature = method.Signature!;

        var declared = signature.ParameterTypes.Count;
        var words = new TypeSignature[declared + (served is null ? 0 : 4) + (hostCall ? 1 : 0)];
        Array.Fill(words, corlib.Int64, 0, declared);
        if (served is not null)
        {
            words[declared] = corlib.Int64.MakeSzArrayType();
            words[declared + 1] = corlib.Int64.MakeSzArrayType();
            words[declared + 2] = corlib.UInt64;
            words[declared + 3] = corlib.Int64;
        }

        if (hostCall) words[^1] = corlib.Object;

        var returns = signature.ReturnType.IsVoid()
            ? (TypeSignature)corlib.Void
            : corlib.Int64;

        var inner = new MethodDefinition(
            Available(type, name),
            MethodAttributes.Private | MethodAttributes.Static,
            MethodSignature.CreateStatic(returns, words));
        type.Methods.Add(inner);

        var innerBody = new CilMethodBody { InitializeLocals = true };
        inner.CilMethodBody = innerBody;
        foreach (var local in form.Locals) innerBody.LocalVariables.Add(local);
        foreach (var instruction in form.Instructions) innerBody.Instructions.Add(instruction);
        BindArguments(inner, innerBody);
        innerBody.Instructions.CalculateOffsets();

        var body = method.CilMethodBody!;
        body.Instructions.Clear();
        body.LocalVariables.Clear();
        body.ExceptionHandlers.Clear();

        CilLocalVariable? band = null;
        CilLocalVariable? frame = null;
        if (served is not null)
        {
            band = new CilLocalVariable(corlib.Int64.MakeSzArrayType());
            frame = new CilLocalVariable(corlib.Int64.MakeSzArrayType());
            body.Declare(band);
            body.Declare(frame);
            Allocate(body.Instructions, served, corlib, band, frame, key, geometry);
        }

        for (var i = 0; i < signature.ParameterTypes.Count; i++)
        {
            body.Instructions.Add(CilOpCodes.Ldarg, method.Parameters[i]);
            if (Widen(signature.ParameterTypes[i]) is { } widen) body.Instructions.Add(widen);
        }

        if (served is not null)
        {
            body.Instructions.Add(CilOpCodes.Ldloc, band!);
            body.Instructions.Add(CilOpCodes.Ldloc, frame!);
            body.Instructions.Add(CilOpCodes.Ldc_I8, unchecked((long)key));

            // The frame base.
            body.Instructions.Add(CilOpCodes.Ldc_I8, 0L);
        }

        if (hostCall)
        {
            method.Signature!.ParameterTypes.Add(corlib.Object);
            method.Parameters.PullUpdatesFromMethodSignature();
            body.Instructions.Add(CilOpCodes.Ldarg, method.Parameters[^1]);
        }

        body.Instructions.Add(CilOpCodes.Call, inner);

        // This only changes the stack width. The lowering already narrows the value.
        if (returns != corlib.Void && signature.ReturnType.ElementType is not (ElementType.I8 or ElementType.U8))
            body.Instructions.Add(CilOpCodes.Conv_I4);

        body.Instructions.Add(CilOpCodes.Ret);
        body.Instructions.CalculateOffsets();
        body.Instructions.OptimizeMacros();
    }

    private static void Allocate(
        CilInstructionCollection il, InjectedRuntime runtime, CorLibTypeFactory corlib,
        CilLocalVariable band, CilLocalVariable frame, ulong key, MemoryMap geometry)
    {
        var cell = corlib.Int64.Type;

        il.Add(CilOpCodes.Ldc_I4, geometry.DefaultCells);
        il.Add(CilOpCodes.Newarr, cell);
        il.Add(CilOpCodes.Stloc, band);

        il.Add(CilOpCodes.Ldc_I4, geometry.FrameCeiling);
        il.Add(CilOpCodes.Newarr, cell);
        il.Add(CilOpCodes.Stloc, frame);

        il.Add(CilOpCodes.Ldloc, band);
        il.Add(CilOpCodes.Ldloc, frame);
        il.Add(CilOpCodes.Ldc_I8, unchecked((long)key));
        il.Add(CilOpCodes.Ldc_I8, (long)geometry.HeapCursorCell);
        il.Add(CilOpCodes.Ldc_I8, (long)geometry.HeapBase);
        il.Add(CilOpCodes.Call, runtime.Poke!);
    }

    private static void BindArguments(MethodDefinition inner, CilMethodBody body)
    {
        foreach (var instruction in body.Instructions)
            if (instruction.OpCode.Code == CilCode.Ldarg && instruction.Operand is int slot)
                instruction.Operand = inner.Parameters[slot];
    }

    private static CilOpCode? Widen(TypeSignature type)
    {
        return type.ElementType switch
        {
            ElementType.I1 or ElementType.I2 or ElementType.I4 => CilOpCodes.Conv_I8,
            ElementType.Boolean or ElementType.Char or ElementType.U1 or ElementType.U2
                or ElementType.U4 => CilOpCodes.Conv_U8,
            _ => null
        };
    }

    private static string Available(TypeDefinition type, string wanted)
    {
        if (type.Methods.All(existing => existing.Name != wanted)) return wanted;

        var counter = 1;
        while (type.Methods.Any(existing => existing.Name == $"{wanted}{counter}")) counter++;

        return $"{wanted}{counter}";
    }
}
