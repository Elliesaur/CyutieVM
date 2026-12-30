using System.Globalization;
using AsmResolver.DotNet;
using AsmResolver.DotNet.Serialized;
using CyutieVM.Core.Compile.Options;
using CyutieVM.Core.Compile.Shaping.Blocks;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Front.AntiDebug;
using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Providers.Activation;
using CyutieVM.Core.Protection.Model;

namespace CyutieVM.Core.Compile.Depth;

/// <summary>Protects a program at a depth by feeding its protected output back in once per level.</summary>
internal static class LevelChain
{
    public static bool Applies(CompileOptions options)
    {
        return TargetEngine.ReinputsLevels(options) && options.DeepestLevel > 0;
    }

    /// <summary>
    ///     Protects a module at the build's depth. Returns the outermost compile with every level beneath it recorded.
    /// </summary>
    public static ProtectedProgram Protect(ModuleDefinition module, CompileOptions options)
    {
        if (options.Nesting == NestingMode.True)
            throw new NotSupportedException(
                "A level made by protecting the output beneath it again has no engine instruction set to narrow. Leave "
                + "nesting forwarded.");

        var deepest = options.DeepestLevel;
        if (deepest > 1)
            throw new NotSupportedException(
                $"This build places a method {deepest} levels beneath the program but the engine this build emits "
                + "supports one. Place every method at level one or use the written runtime with the bench engine.");

        foreach (var engine in options.Envelope.FixedAt.Keys)
            if (engine > deepest)
                throw new NotSupportedException(
                    $"This build fixes forms at engine {engine} but it has only engines 0 to {deepest}. Engine 0 runs "
                    + "the program.");
        LevelNarrowing.RefusePins(options.Envelope, deepest);
        var directory = Path.GetDirectoryName(module.FilePath) ?? Directory.GetCurrentDirectory();
        List<string> levels = [];
        var input = module;
        var named = LevelPlan.Of(input, options);
        IReadOnlyList<string> algorithms = [];
        IReadOnlyList<string>? concurrent = null;
        long laid = 0;
        IReadOnlySet<long>? numbers = null;
        var formed = 0;
        List<string> learned = [];
        FormDescription? held = null;
        var records = UsesRecords(options);
        string? antiDebugHost = null;
        AntiDebugInjection? antiDebug = null;
        CodeCopies copies = default;

        for (var level = deepest; level >= 1; level--)
        {
            var bars = LevelNarrowing.Bars(options.Envelope.ForEngine(deepest - level), held, options.Envelope, deepest - level);
            var beneath = LowerLevelOptions(options, level, named, input, NativeMethods(options, level, input, algorithms), records) with
            {
                LowerLevelConcurrent = concurrent,
                WrittenBelow = laid,
                NumbersBelow = numbers
            };
            beneath = beneath with
            {
                // The front end rewrites only apply to the program the caller wrote. Later compiles read a level's
                // output and skip them.
                CopyLimit = level == deepest ? beneath.CopyLimit : 0,
                StringRuns = level == deepest && beneath.StringRuns,
                ProgramChanges = level == deepest ? beneath.ProgramChanges : ProgramChanges.None,
                AntiDebugHolder = antiDebugHost,
                Envelope = LevelNarrowing.NarrowByCount(
                    LevelNarrowing.NarrowByName(
                        LevelNarrowing.NarrowByHome(LevelNarrowing.Narrow(beneath.Envelope, bars, level), held), held),
                    held)
            };
            var compiled = level == deepest
                ? new WholeProgramCompiler(beneath).Compile(input)
                : CompileLevel(new WholeProgramCompiler(beneath), input, level);
            var chosen = compiled.Engine?.Description;
            antiDebugHost = compiled.AntiDebugHolder ?? antiDebugHost;
            antiDebug = compiled.AntiDebugInjected ?? antiDebug;
            if (level == deepest) copies = compiled.Copies;
            LevelNarrowing.RefuseShared(held, chosen, level);
            levels.Add(Describe(level, deepest, compiled, LevelNarrowing.Describe(bars, chosen), records));
            learned.AddRange(compiled.EngineKnobs
                .Where(knob => knob.StartsWith(KnobMeaning.PatternsLearned, StringComparison.Ordinal))
                .Select(knob => $"level {level} {knob}"));
            held = chosen;

            algorithms = [.. algorithms.Union(compiled.Engine?.AlgorithmTypes ?? [], StringComparer.Ordinal)];
            concurrent = compiled.ConcurrentEntry;
            laid = compiled.PositionsWritten;
            numbers = compiled.Numbers;
            formed += compiled.Engine?.FormedValues ?? 0;
            input = ReadAgain(compiled.Module, input, directory, level);
            named = named.Again(input, compiled.UnselectedMethods);
        }

        levels.Reverse();

        var top = Settings(options, 0);
        var topBars = LevelNarrowing.Bars(options.Envelope.ForEngine(deepest), held, options.Envelope, deepest);
        var outermost = options with
        {
            Depth = 0,
            Protections = top.Protections is { } plan ? ProtectionPlan.Parse(plan, 1) : options.Protections,
            Variant = top.Variant ?? options.Variant,
            Dispersal = top.Dispersal ?? options.Dispersal,
            OpaqueEdges = top.OpaqueEdges ?? options.OpaqueEdges,
            RoundTripPasses = top.RoundTripPasses ?? options.RoundTripPasses,
            HardeningBudget = top.HardeningBudget ?? options.HardeningBudget,
            Metamorphic = top.Metamorphic ?? options.Metamorphic,
            NativeMethods = NativeMethods(options, 0, input, algorithms),
            CopyLimit = 0,
            StringRuns = false,
            ProgramChanges = ProgramChanges.None,
            AntiDebugHolder = antiDebugHost,
            ReadsLevelOutput = true,
            ProgramsAsRecords = false,
            InnermostHoldsRecords = records,
            LowerLevelConcurrent = concurrent,
            WrittenBelow = laid,
            NumbersBelow = numbers,
            Envelope = LevelNarrowing.NarrowByCount(
                LevelNarrowing.NarrowByName(
                    LevelNarrowing.NarrowByHome(
                        LevelNarrowing.Narrow(options.Envelope.ForEngine(options.DeepestLevel), topBars, 0), held),
                    held),
                held),
            SelectedMethods = named.MethodsAtLevel(input, 0),
            MasksValues = named.HoldsMethods(0),
            ExportedMethods = named.Exports,
            PreservedMethods = named.Preserved,
            MethodDepths = new Dictionary<MethodDefinition, int>(),
            Secret = null,
            SecretGuard = null,
            SecretUnlock = null,
            AcceptedReadable = []
        };

        var program = CompileLevel(new WholeProgramCompiler(outermost, levels), input, 0);
        program.AntiDebugInjected ??= antiDebug;
        program.Copies = copies;
        program.FormedBelow = formed;
        var outer = program.Engine?.Description;
        LevelNarrowing.RefuseShared(held, outer, 0);
        program.Levels = [.. program.Levels, "level 0 (the outermost engine): "
            + $"{LevelNarrowing.Describe(topBars, outer)}"];
        program.EngineKnobs = [.. program.EngineKnobs, .. learned];

        return program;
    }

    private static bool UsesRecords(CompileOptions options)
    {
        return options.Storage switch
        {
            ProgramStorage.Records => true,
            ProgramStorage.Blocks => false,
            _ => KnobMeaning.RequestsRecords(options)
        };
    }

    private static CompileOptions LowerLevelOptions(
        CompileOptions options,
        int level,
        LevelPlan named,
        ModuleDefinition input,
        IReadOnlySet<MethodDefinition> kept,
        bool records)
    {
        var innermost = level == options.DeepestLevel;
        var stated = Settings(options, level);
        if (stated.Protections?.Split(',').Any(named => named.Trim().StartsWith(ProtectionRegistry.Integrity, StringComparison.Ordinal)) == true)
            throw new NotSupportedException(
                "Level " + level.ToString(CultureInfo.InvariantCulture) + " enables the protection '"
                + ProtectionRegistry.Integrity + "'. It reads the assembly the engine ships in and the compile "
                + "above writes another one and the readings could never match. Enable it at level 0.");
        var envelope = options.Envelope.ForEngine(options.DeepestLevel - level);
        if (!envelope.BarredProtocols.Contains(CallProtocols.TailBar, StringComparer.Ordinal))
            envelope = envelope with { BarredProtocols = [.. envelope.BarredProtocols, CallProtocols.TailBar] };

        return options with
        {
            DumpProgramTo = options.DumpProgramTo is { } dump
                ? string.Create(CultureInfo.InvariantCulture, $"{dump}.level{level}")
                : null,
            Depth = 0,
            FeedsNextLevel = true,
            Keys = options.Keys.ForLevel(level),
            Protections = stated.Protections is { } plan ? ProtectionPlan.Parse(plan, 1) : ProtectionPlan.Nothing,
            Extraction = ExtractionPolicy.Cost,
            OpaqueEdges = stated.OpaqueEdges ?? 0,
            Variant = stated.Variant ?? 0,
            Dispersal = stated.Dispersal ?? 0,
            RoundTripPasses = stated.RoundTripPasses ?? 1,
            HardeningBudget = stated.HardeningBudget ?? options.HardeningBudget,
            Metamorphic = stated.Metamorphic ?? false,
            NativeMethods = kept,
            ReadsLevelOutput = !innermost,
            ProgramsAsRecords = innermost && records,
            // Only the innermost level contains a secret to bind the instrumentation response to. Nothing is bound
            // under an engine that looks at the process itself.
            Instrumentation = innermost && !LooksItself(options)
                ? options.Instrumentation
                : InstrumentationResponse.Ignored,
            Envelope = envelope,
            SelectedMethods = named.MethodsAtLevel(input, level),
            MasksValues = named.HoldsMethods(level),
            ExportedMethods = named.Exports,
            PreservedMethods = named.Preserved,
            MethodDepths = new Dictionary<MethodDefinition, int>(),
            Secret = innermost ? options.Secret : null,
            SecretGuard = innermost ? options.SecretGuard : null,
            SecretUnlock = innermost ? options.SecretUnlock : null,
            AcceptedReadable = innermost ? options.AcceptedReadable : []
        };
    }

    private static bool LooksItself(CompileOptions options)
    {
        return options is { Instrumentation: InstrumentationResponse.Silent, NativeAot: false } && options.HasIntegrity;
    }

    private static LevelSettings Settings(CompileOptions options, int level)
    {
        return options.LevelSettings.TryGetValue(level, out var stated) ? stated : new LevelSettings();
    }

    private static IReadOnlySet<MethodDefinition> NativeMethods(
        CompileOptions options, int level, ModuleDefinition input, IReadOnlyCollection<string> algorithms)
    {
        HashSet<MethodDefinition> kept = new(ReferenceEqualityComparer.Instance);
        AddHostClassMethods(input, kept);
        if (algorithms.Count == 0 || Settings(options, level).CryptoNative == false) return kept;

        HashSet<string> named = new(algorithms, StringComparer.Ordinal);
        foreach (var type in input.GetAllTypes())
        {
            var outermost = type;
            while (outermost.DeclaringType is { } declaring) outermost = declaring;
            if (!named.Contains(outermost.FullName)) continue;

            foreach (var method in type.Methods)
                if (method.CilMethodBody is not null)
                    kept.Add(method);
        }

        return kept;
    }

    private static void AddHostClassMethods(ModuleDefinition input, HashSet<MethodDefinition> kept)
    {
        // Makers stay as CLR code because only the host can create an object without running a constructor.
        kept.UnionWith(HostObjectsRewrite.InnerMakers(input));

        foreach (var held in HostObjectsRewrite.InnerHostClasses(input))
        foreach (var method in held.Methods)
            if (method.CilMethodBody is not null)
                kept.Add(method);
    }

    private static ProtectedProgram CompileLevel(WholeProgramCompiler compiler, ModuleDefinition input, int level)
    {
        try
        {
            return compiler.Compile(input);
        }
        catch (NotSupportedException refused) when (input.Assembly?.Name is { } name)
        {
            throw new NotSupportedException(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"The compile of level {level} over '{name}' from the level beneath it refused: ")
                + refused.Message,
                refused);
        }
    }

    private static string Describe(int level, int deepest, ProtectedProgram compiled, string narrowed, bool records)
    {
        var which = level == deepest ? "the program" : $"level {level + 1}";
        var engine = compiled.Engine is { } emitted
            ? string.Create(CultureInfo.InvariantCulture, $"an engine of {emitted.Types} types")
            : "the bench";
        var held = string.Empty;
        if (level == deepest) held = records ? ", held as records" : ", compiled as blocks";

        return string.Create(
            CultureInfo.InvariantCulture,
            $"level {level}: {which} as {compiled.Bytecode.Length} bytes of bytecode run by {engine}{held}, "
            + $"{compiled.MethodsVirtualized} methods virtualized and {compiled.Fallbacks.Count} kept as CLR code, {narrowed}");
    }

    private static ModuleDefinition ReadAgain(
        ModuleDefinition written, ModuleDefinition input, string directory, int level)
    {
        using var stream = new MemoryStream();
        written.Write(stream);
        if (EngineInstruments.LevelsDirectory is { } kept)
        {
            Directory.CreateDirectory(kept);
            File.WriteAllBytes(
                Path.Combine(kept, string.Create(CultureInfo.InvariantCulture, $"level{level}.dll")), stream.ToArray());
        }

        var parameters = new ModuleReaderParameters(directory);
        if (input.RuntimeContext is not { } runtime)
            return ModuleDefinition.FromBytes(stream.ToArray(), parameters);

        // A level's output has no target framework attribute and is loaded under the runtime of its input.
        var context = new RuntimeContext(runtime.TargetRuntime, null, null, parameters, [directory]);

        return context.LoadAssembly(stream.ToArray()).ManifestModule
               ?? throw new NotSupportedException($"Level {level}'s output has no manifest module to compile again.");
    }

    private sealed class LevelPlan
    {
        private const int NoLevel = -1;

        private readonly IReadOnlyList<(MethodDefinition Method, int Level)> _program;
        private readonly IReadOnlyList<MethodDefinition>? _preservedMethods;
        private readonly int _floor;

        private LevelPlan(
            IReadOnlyList<(MethodDefinition Method, int Level)> program,
            int floor,
            IReadOnlyList<MethodDefinition> exported,
            IReadOnlyList<MethodDefinition>? preserved)
        {
            _program = program;
            _floor = floor;
            Exports = exported;
            _preservedMethods = preserved;
        }

        /// <summary>Gets the exports in the order they were named.</summary>
        public IReadOnlyList<MethodDefinition> Exports { get; }

        public IReadOnlySet<MethodDefinition>? Preserved =>
            _preservedMethods is null ? null : new HashSet<MethodDefinition>(_preservedMethods, ReferenceEqualityComparer.Instance);

        /// <summary>
        ///     Resolves the members named by a build's options in the module given to the innermost compile.
        /// </summary>
        public static LevelPlan Of(ModuleDefinition module, CompileOptions options)
        {
            var entry = module.ManagedEntryPointMethod;
            List<(MethodDefinition, int)> program = [];
            foreach (var method in MethodsWithCode(module))
            {
                // Methods named by the secret go to the innermost level because it alone contains the secret.
                var level = options.SelectedMethods is { } selected && !selected.Contains(method)
                    ? NoLevel
                    : ReferenceEquals(method, entry) || IsNamedBySecret(method, options)
                        ? options.DeepestLevel
                        : Math.Max(options.Depth, options.MethodDepths.GetValueOrDefault(method));
                program.Add((method, level));
            }

            return new LevelPlan(
                program,
                options.Depth,
                options.ExportedMethods,
                options.PreservedMethods is { } preserved ? [.. preserved] : null);
        }

        /// <summary>
        ///     Finds the same members in the output of the level just compiled and adds the methods it kept as CLR
        ///     code.
        /// </summary>
        public LevelPlan Again(ModuleDefinition module, IReadOnlySet<MethodDefinition> kept)
        {
            var byName = module.GetAllTypes()
                .SelectMany(type => type.Methods)
                .GroupBy(method => method.FullName, StringComparer.Ordinal)
                .ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);

            MethodDefinition Find(MethodDefinition member)
            {
                return byName.TryGetValue(member.FullName, out var found)
                    ? found
                    : throw new NotSupportedException(
                        $"This build names '{member.FullName}' but the level beneath left no member of that name for "
                        + "the level above.");
            }

            // A method virtualized by this level is absent from its output. The levels above protect it together with
            // this level.
            List<(MethodDefinition, int)> program = [];
            foreach (var (method, level) in _program)
                if (byName.TryGetValue(method.FullName, out var found))
                    program.Add((found, level));

            // A method the compile wrote for kept code goes to the same level as an unplaced method.
            var named = new HashSet<MethodDefinition>(
                _program.Select(one => one.Method), ReferenceEqualityComparer.Instance);
            foreach (var method in kept)
                if (!named.Contains(method) && byName.TryGetValue(method.FullName, out var found))
                    program.Add((found, _floor));

            return new LevelPlan(program, _floor, [.. Exports.Select(Find)], _preservedMethods?.Select(Find).ToList());
        }

        /// <summary>
        ///     Returns every member with a body that a level's compile virtualizes. The methods placed beneath it are
        ///     left out and <c>null</c> means there are none.
        /// </summary>
        public IReadOnlySet<MethodDefinition>? MethodsAtLevel(ModuleDefinition module, int level)
        {
            var beneath = new HashSet<MethodDefinition>(
                _program.Where(one => one.Level < level).Select(one => one.Method), ReferenceEqualityComparer.Instance);
            if (beneath.Count == 0) return null;

            return new HashSet<MethodDefinition>(
                MethodsWithCode(module).Where(method => !beneath.Contains(method)), ReferenceEqualityComparer.Instance);
        }

        public bool HoldsMethods(int level)
        {
            return _program.Any(one => one.Level == level);
        }

        private static bool IsNamedBySecret(MethodDefinition method, CompileOptions options)
        {
            var name = method.FullName;

            return options.SecretGuards.Contains(name, StringComparer.Ordinal)
                   || string.Equals(name, options.SecretUnlock, StringComparison.Ordinal);
        }

        private static IEnumerable<MethodDefinition> MethodsWithCode(ModuleDefinition module)
        {
            return module.GetAllTypes().SelectMany(type => type.Methods).Where(method => method.CilMethodBody is not null);
        }
    }
}
