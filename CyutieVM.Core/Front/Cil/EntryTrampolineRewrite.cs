using System.Runtime.CompilerServices;
using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Collections;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Arrays;
using CyutieVM.Core.Front.Cil.Extensions;
using CyutieVM.Core.Front.Reflection;
using MethodAttributes = AsmResolver.PE.DotNet.Metadata.Tables.MethodAttributes;
using TypeAttributes = AsmResolver.PE.DotNet.Metadata.Tables.TypeAttributes;

namespace CyutieVM.Core.Front.Cil;

/// <summary>
///     Adds one entry trampoline per exported method. Callers outside the program enter the blob at this body.
/// </summary>
internal static class EntryTrampolineRewrite
{
    private static readonly ConditionalWeakTable<MethodDefinition, object> Trampolines = new();

    private static readonly ConditionalWeakTable<MethodDefinition, object> Told = new();

    /// <summary>Adds a trampoline for each exported method in the given order.</summary>
    public static IReadOnlyList<MethodDefinition> Apply(
        ModuleDefinition module, IReadOnlyList<MethodDefinition> exports, int first = 0,
        MethodDefinition? tell = null)
    {
        var copies = new ArrayCopies(module);
        var trampolines = new List<MethodDefinition>(exports.Count);
        for (var ordinal = 0; ordinal < exports.Count; ordinal++)
            trampolines.Add(TrampolineFor(exports[ordinal], first + ordinal, tell, copies));

        return trampolines;
    }

    /// <summary>Determines whether a method is a trampoline. Only the host calls one.</summary>
    public static bool IsTrampoline(MethodDefinition method)
    {
        return Trampolines.TryGetValue(method, out _);
    }

    /// <summary>
    ///     Determines whether a trampoline returns an object to the host as the number that finds its holder.
    /// </summary>
    public static bool ReturnsHostObject(MethodDefinition method)
    {
        return Told.TryGetValue(method, out _);
    }

    /// <summary>Adds an entry method that runs the module initializer of a module without an entry point.</summary>
    public static MethodDefinition AddSilentEntry(ModuleDefinition module)
    {
        // The name starts with a thin space that C# source cannot produce. The lifter would skip a name in angle
        // brackets as compiler written.
        var owner = new TypeDefinition(
            null,
            "\u2009entry",
            TypeAttributes.NotPublic | TypeAttributes.Abstract | TypeAttributes.Sealed | TypeAttributes.Class,
            module.CorLibTypeFactory.Object.Type);
        module.TopLevelTypes.Add(owner);

        var entry = new MethodDefinition(
            "<entry>$start",
            MethodAttributes.Private | MethodAttributes.Static | MethodAttributes.HideBySig,
            MethodSignature.CreateStatic(module.CorLibTypeFactory.Int32));
        owner.Methods.Add(entry);

        if (AdoptInitializer(module, entry))
            return entry;

        var body = new CilMethodBody();
        body.Instructions.Add(CilOpCodes.Ldc_I4_0);
        body.Instructions.Add(CilOpCodes.Ret);
        body.Instructions.CalculateOffsets();
        entry.CilMethodBody = body;

        return entry;
    }

    private static bool AdoptInitializer(ModuleDefinition module, MethodDefinition entry)
    {
        var moduleType = module.GetModuleType();
        var initializer = moduleType?.GetStaticConstructor();
        if (moduleType is null || initializer?.CilMethodBody is not { } adopted)
            return false;

        initializer.CilMethodBody = null;
        moduleType.Methods.Remove(initializer);

        // The entry returns a value. Every return of the initializer must return zero.
        var instructions = adopted.Instructions;
        for (var i = 0; i < instructions.Count; i++)
        {
            if (instructions[i].OpCode.Code != CilCode.Ret) continue;

            instructions[i].OpCode = CilOpCodes.Ldc_I4_0;
            instructions.Insert(i + 1, new CilInstruction(CilOpCodes.Ret));
            i++;
        }

        adopted.SizeBranches();
        entry.CilMethodBody = adopted;
        return true;
    }

    private static MethodDefinition TrampolineFor(
        MethodDefinition export, int ordinal, MethodDefinition? tell, ArrayCopies copies)
    {
        if (export is null)
            throw new InvalidOperationException($"Export {ordinal} is null; an export names a method of the module.");
        if (!export.IsStatic && tell is null)
            throw new InvalidOperationException(
                $"'{export.FullName}' cannot be exported because it is an instance method and this compiler cannot yet "
                + "marshal a receiver across the boundary.");
        if (export.GenericParameters.Count > 0 || export.DeclaringType?.GenericParameters.Count > 0)
            throw new InvalidOperationException(
                $"'{export.FullName}' cannot be exported: a generic definition has no single body to enter.");
        if (export.CilMethodBody is null)
            throw new InvalidOperationException(
                $"'{export.FullName}' cannot be exported: it has no body to enter.");
        if (export.DeclaringType is not { } owner)
            throw new InvalidOperationException(
                $"'{export.FullName}' cannot be exported: it has no declaring type to carry its trampoline.");

        // An angle bracket prefix marks this as compiler written to keep other passes from treating it as a declared
        // method.
        var signature = export.Signature!;
        var returnsArray = ArrayMarshalSynthesis.IsCopiedAtEntry(signature.ReturnType, true);
        var told = tell is not null && (HostObjectTypes.IsPassedAsHostObject(signature.ReturnType) || returnsArray);
        List<TypeSignature> takes = [];
        if (!export.IsStatic) takes.Add(owner.ToTypeSignature());
        takes.AddRange(signature.ParameterTypes.Select(parameter => Crossed(export.DeclaringModule!, parameter)));

        var trampoline = new MethodDefinition(
            $"<entry>${ordinal}",
            MethodAttributes.Private | MethodAttributes.Static | MethodAttributes.HideBySig,
            MethodSignature.CreateStatic(
                told ? export.DeclaringModule!.CorLibTypeFactory.Int64 : signature.ReturnType, takes));

        trampoline.Parameters.PullUpdatesFromMethodSignature();

        // The method works on an engine copy of a host array. Writes go back to the host's list.
        var body = new CilMethodBody();
        var il = body.Instructions;
        var receivers = export.IsStatic ? 0 : 1;
        List<(Parameter Host, CilLocalVariable Copy, MethodDefinition ToHost)> written = [];
        for (var i = 0; i < takes.Count; i++)
        {
            il.Add(CilOpCodes.Ldarg, trampoline.Parameters[i]);
            if (i >= receivers && IsBoxedValue(signature.ParameterTypes[i - receivers]))
            {
                il.Add(CilOpCodes.Unbox_Any, signature.ParameterTypes[i - receivers].ToTypeDefOrRef());
                continue;
            }

            if (i < receivers || signature.ParameterTypes[i - receivers] is not SzArrayTypeSignature array
                              || !ArrayMarshalSynthesis.IsCopiedAtEntry(array, false))
                continue;

            var (fromHost, toHost) = copies.Run(array);
            var copy = new CilLocalVariable(array);
            body.LocalVariables.Add(copy);
            written.Add((trampoline.Parameters[i], copy, toHost));
            il.Add(CilOpCodes.Ldc_I4_1);
            il.Add(CilOpCodes.Call, fromHost);
            il.Add(CilOpCodes.Dup);
            il.Add(CilOpCodes.Stloc, copy);
        }

        il.Add(CilOpCodes.Call, export);
        if (returnsArray)
        {
            il.Add(CilOpCodes.Ldc_I4_0);
            il.Add(CilOpCodes.Call, copies.Outward(signature.ReturnType));
        }
        else if (told && ArrayMarshalSynthesis.ReturnsCopiedArray(signature.ReturnType)
                      && copies.CopiesOut(signature.ReturnType))
        {
            // A returned sequence may be an engine array. It is copied for the host if so and passed unchanged
            // otherwise.
            il.Add(CilOpCodes.Call, AsSequence(export.DeclaringModule!, signature.ReturnType));
        }

        foreach (var (host, copy, toHost) in written)
        {
            il.Add(CilOpCodes.Ldloc, copy);
            il.Add(CilOpCodes.Ldarg, host);
            il.Add(CilOpCodes.Ldc_I4_1);
            il.Add(CilOpCodes.Call, toHost);
        }

        if (told) il.Add(CilOpCodes.Call, tell!);
        il.Add(CilOpCodes.Ret);
        il.CalculateOffsets();
        trampoline.CilMethodBody = body;

        owner.Methods.Add(trampoline);
        Trampolines.Add(trampoline, Trampolines);
        if (told) Told.Add(trampoline, Told);

        return trampoline;
    }

    private static MethodSpecification AsSequence(ModuleDefinition module, TypeSignature listing)
    {
        var element = ((GenericInstanceTypeSignature)listing).TypeArguments[0];
        var asEnumerable = (IMethodDefOrRef)module.DefaultImporter.ImportMethod(
            typeof(Enumerable).GetMethod(nameof(Enumerable.AsEnumerable))
            ?? throw new InvalidOperationException("Enumerable.AsEnumerable was not found."));

        return new MethodSpecification(asEnumerable, new GenericInstanceMethodSignature([element]));
    }

    // An array from the host is passed as a list of its elements. A framework value arrives boxed as a host object and
    // is unboxed. A nullable is read the way the framework unboxes it.
    private static TypeSignature Crossed(ModuleDefinition module, TypeSignature declared)
    {
        if (IsBoxedValue(declared)) return module.CorLibTypeFactory.Object;

        return declared is SzArrayTypeSignature { BaseType: var element }
               && ArrayMarshalSynthesis.IsCopiedAtEntry(declared, false)
            ? module.DefaultImporter.ImportType(typeof(IList<>)).MakeGenericInstanceType(false, [element])
            : declared;
    }

    private static bool IsBoxedValue(TypeSignature declared)
    {
        return declared.IsValueType && HostObjectTypes.IsPassedAsHostObject(declared);
    }

    private sealed class ArrayCopies
    {
        private readonly IReadOnlyDictionary<string, (MethodDefinition FromHost, MethodDefinition ToHost)> _runs;
        private readonly IReadOnlyDictionary<string, (MethodDefinition Outward, MethodDefinition Inward)> _pairs;

        internal ArrayCopies(ModuleDefinition module)
        {
            List<MethodDefinition> methods = [.. module.GetAllTypes().SelectMany(type => type.Methods)];
            _runs = ArrayMarshalSynthesis.FindHostRunRoutines(methods);
            _pairs = ArrayMarshalSynthesis.In(methods);
        }

        internal (MethodDefinition FromHost, MethodDefinition ToHost) Run(TypeSignature array)
        {
            return _runs.TryGetValue(Key(array), out var run)
                ? run
                : throw new InvalidOperationException($"No routine copies a '{array.FullName}' the host passes in.");
        }

        internal bool CopiesOut(TypeSignature run)
        {
            return ArrayMarshalSynthesis.ElementOf(run) is { } element && _pairs.ContainsKey(element);
        }

        internal MethodDefinition Outward(TypeSignature array)
        {
            return _pairs.TryGetValue(Key(array), out var pair)
                ? pair.Outward
                : throw new InvalidOperationException($"No routine copies a '{array.FullName}' out to the host.");
        }

        private static string Key(TypeSignature array)
        {
            return ArrayMarshalSynthesis.ElementOf(array)
                   ?? throw new InvalidOperationException($"No routine copies '{array.FullName}' across.");
        }
    }
}
