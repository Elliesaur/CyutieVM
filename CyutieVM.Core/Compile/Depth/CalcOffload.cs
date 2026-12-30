using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using CyutieVM.Core.Compile.Injection;
using CyutieVM.Core.Diagnostics;
using CyutieVM.Core.Select.Sets;
using CyutieVM.Core.Vm.TinyVm;
using ElementType = AsmResolver.PE.DotNet.Metadata.Tables.ElementType;
using TypeAttributes = AsmResolver.PE.DotNet.Metadata.Tables.TypeAttributes;

namespace CyutieVM.Core.Compile.Depth;

/// <summary>Compiles the calcs a build offloads into a program of their own.</summary>
internal static class CalcOffload
{
    private static readonly ElementType[] Words =
    [
        ElementType.I4, ElementType.U4, ElementType.I8, ElementType.U8, ElementType.Boolean
    ];

    public static OffloadedCalcProgram? Build(CompileOptions options)
    {
        if (options.OffloadedCalcs.Count == 0) return null;

        var module = RuntimeSource.OpenRuntimeAssembly();
        var injectable = RuntimeSource.InjectableTypes(module);

        var calcs = new List<MethodDefinition>(options.OffloadedCalcs.Count);
        foreach (var name in options.OffloadedCalcs)
        {
            var calc = FindByName(injectable, name);

            // This is checked before the signature because a body the level is made of can never be offloaded.
            Outside(calc);
            Readable(calc);
            calcs.Add(calc);
        }

        // The closure is needed because every type initializer left unselected becomes a host call.
        var closure = Closure(calcs, injectable);
        Alone(module, closure);

        // Protection stays off because sealing would use the very key derivation that this calc offloads. The level
        // protects it.
        var chosen = new CompileOptions
        {
            Keys = options.Keys,
            EnableProtection = false,
            InstructionSet = InstructionSetSource.Chosen,
            RequiredOperations = options.SetRequirements(),

            // The calc program and the member that reads it must share one fusion plan.
            FusionPlan = options.FusionPlan ?? FusionPlan.Unfilled(options.FusedPositions),
            ExportedMethods = calcs,
            SelectedMethods = new HashSet<MethodDefinition>(closure, ReferenceEqualityComparer.Instance),
            StoredEngine = options.StoredEngine
        };

        var program = new WholeProgramCompiler(chosen).Compile(module);

        // Unselected methods are reported as fallbacks too. Only a named calc among them is an error.
        var refused = program.Fallbacks
            .Where(fallback => calcs.Any(calc => ReferenceEquals(calc, fallback.Method)))
            .ToArray();

        if (refused.Length > 0)
            throw new NotSupportedException(
                "A calc this build offloaded did not virtualize: "
                + string.Join("; ", refused.Select(one => $"{one.OriginalName}: {one.Reason}")));

        // The port that runs a calc contains only its constants. A host call would fail inside the level with a null
        // reference.
        if (program.Externals.Calls.Count > 0)
            throw new NotSupportedException(
                "An offloaded calc calls outside its own program and a calc can reach no service: "
                + string.Join("; ", program.Externals.Calls.Values
                    .Select(one => one.Reference.ToString())
                    .Distinct()
                    .Take(8)));

        // In a stack of two the outermost reads the set of the innermost. With one level it reads the calc.
        var deep = options.OffloadLevel > 1;

        // A calc's program is only read at a level and is never interleaved.
        var readings = ContainerAssignment.For(variant: 1, options.OffloadLevel, weaving: false);
        var dump = options.DumpProgramTo;
        // The members that read the calc must be built from the same description as its program. Any other reads its
        // values wrongly.
        var plan = options.FusionPlan ?? FusionPlan.Unfilled(options.FusedPositions);
        var calcGuest = chosen.Engine.AtLevel(0) with { FusionPlan = plan };
        var calcBeneath = chosen.Engine.AtLevel(2) with { FusionPlan = plan };

        var requested = new InterpreterRequest
        {
            Keys = options.Keys,
            Protect = false,
            Reads = deep ? calcBeneath : calcGuest,
            ContainedEngine = options.StoredEngine,
            Require = options.SetRequirements(),
            Nesting = options.Nesting,
            ReadsUnder = readings.HostEntry,
            WrittenFor = readings.Interpreters,
            DumpTo = dump is null ? null : ProgramDump.Beside(dump, "calc-entered"),
            Fusion = plan
        };

        var outer = InnerInterpreter.Build(requested);
        var stacked = deep
            ? InnerInterpreter.Stack(
                requested with
                {
                    Reads = calcGuest, ReadsUnder = readings.Guest, WrittenFor = readings.Inner,
                    DumpTo = dump is null ? null : ProgramDump.Beside(dump, "calc-stacked")
                },
                outer)
            : null;

        return new OffloadedCalcProgram(
            program.Container.Write(readings.Guest),
            options.Memory.HeapBase + program.StaticCells,
            [],
            [.. program.EntryAddresses],
            outer,
            options.OffloadLevel,
            stacked,
            readings);
    }

    private static readonly string[] LevelTypeNames =
    [
        nameof(CalcHost), nameof(DepthStack), nameof(DepthCall), nameof(DepthWrapper), nameof(DepthHost),
        nameof(Materialiser)
    ];

    public static MethodDefinition FindByName(IReadOnlyList<TypeDefinition> injectable, string name)
    {
        var split = name.LastIndexOf('.');
        if (split <= 0 || split == name.Length - 1)
            throw new NotSupportedException(
                $"'{name}' does not name a calc. Write a calc as its declaring type and member like "
                + "KeyedDispatch.RegionKey.");

        var owner = name[..split];
        var member = name[(split + 1)..];

        var type = injectable.FirstOrDefault(one => one.Name?.ToString() == owner)
                   ?? throw new NotSupportedException(
                       $"'{name}' reaches nothing because the runtime this compiler injects has no type named "
                       + $"'{owner}'.");

        var found = type.Methods.Where(one => one.Name?.ToString() == member).ToArray();

        return found.Length switch
        {
            1 => found[0],
            0 => throw new NotSupportedException(
                $"'{name}' reaches nothing because '{owner}' has no member named '{member}'."),
            _ => throw new NotSupportedException(
                $"'{name}' does not choose one member because '{owner}' has {found.Length} members named '{member}'.")
        };
    }

    private static void Alone(
        ModuleDefinition module,
        IReadOnlyCollection<MethodDefinition> closure)
    {
        // The module type has to survive the strip. A module without it cannot be written.
        var moduleType = module.GetModuleType();

        var holder = new TypeDefinition(
            null,
            "\u2009calcs",
            TypeAttributes.Public | TypeAttributes.Abstract | TypeAttributes.Sealed
            | TypeAttributes.Class,
            module.CorLibTypeFactory.Object.Type);

        foreach (var member in closure)
        {
            member.DeclaringType?.Methods.Remove(member);
            holder.Methods.Add(member);
        }

        module.TopLevelTypes.Clear();
        if (moduleType is not null) module.TopLevelTypes.Add(moduleType);
        module.TopLevelTypes.Add(holder);
    }

    private static IReadOnlyCollection<MethodDefinition> Closure(
        IReadOnlyList<MethodDefinition> calcs, IReadOnlyList<TypeDefinition> injectable)
    {
        var known = new HashSet<MethodDefinition>(
            injectable.SelectMany(one => one.Methods), ReferenceEqualityComparer.Instance);
        var seen = new HashSet<MethodDefinition>(calcs, ReferenceEqualityComparer.Instance);
        var pending = new Queue<MethodDefinition>(seen);

        while (pending.Count > 0)
        {
            if (pending.Dequeue().CilMethodBody is not { } body) continue;

            foreach (var instruction in body.Instructions)
                if (instruction.Operand is MethodDefinition called
                    && known.Contains(called)
                    && seen.Add(called))
                    pending.Enqueue(called);
        }

        return seen;
    }

    private static void Outside(MethodDefinition calc)
    {
        if (Array.IndexOf(LevelTypeNames, calc.DeclaringType?.Name?.ToString() ?? string.Empty) < 0)
            return;

        throw new NotSupportedException(
            $"'{calc.FullName}' cannot be offloaded because a level is made of it.");
    }

    /// <summary>Returns how a type passed to a calc as a single value is widened.</summary>
    public static ElementType? Word(TypeSignature? type)
    {
        return type is not null && Array.IndexOf(Words, type.ElementType) >= 0
            ? type.ElementType
            : null;
    }

    private static void Readable(MethodDefinition calc)
    {
        if (!calc.IsStatic || calc.GenericParameters.Count > 0
            || calc.DeclaringType?.GenericParameters.Count > 0)
            throw new NotSupportedException(
                $"'{calc.FullName}' cannot be offloaded because a calc must be a static non generic method.");

        if (calc.Signature is not { } signature)
            throw new NotSupportedException(
                $"'{calc.FullName}' has no signature and nothing can be entered for it.");

        if (Word(signature.ReturnType) is null)
            throw new NotSupportedException(
                $"'{calc.FullName}' cannot be offloaded: it returns '{signature.ReturnType.FullName}' but a calc "
                + "returns a 64-bit value.");

        foreach (var parameter in signature.ParameterTypes)
            if (Word(parameter) is null)
                throw new NotSupportedException(
                    $"'{calc.FullName}' cannot be offloaded: it takes '{parameter.FullName}' but a calc takes 64-bit "
                    + "values.");
    }
}
