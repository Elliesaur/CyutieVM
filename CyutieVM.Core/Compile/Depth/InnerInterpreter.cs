using AsmResolver.DotNet;
using CyutieVM.Core.Compile.Builder;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Compile.Options;
using CyutieVM.Core.Diagnostics;
using CyutieVM.Core.Protection.Encoding;
using CyutieVM.Core.Select.Sets;
using CyutieVM.Core.Vm;
using CyutieVM.Core.Vm.TinyVm;

namespace CyutieVM.Core.Compile.Depth;

/// <summary>Compiles the interpreter that runs one level down.</summary>
internal static class InnerInterpreter
{
    public static InterpreterFamily For(
        CompileOptions options, bool needed, ContainerAssignment assignment)
    {
        if (!needed) return new InterpreterFamily(null, null, null);

        // Deep means the depth reached. It can exceed the configured depth when a method is assigned level two.
        var deep = options.DeepestLevel > 1;

        // Each tier dumps to its own path to keep one level's program from overwriting another.
        var dump = options.DumpProgramTo;
        var plan = options.FusionPlan ?? FusionPlan.Unfilled(options.FusedPositions);

        // Rebuilding these descriptions from parts could give a set of another size or another seed than the program
        // uses.
        var guest = options.Engine.AtLevel(0) with { FusionPlan = plan };
        var beneath = options.Engine.AtLevel(2) with { FusionPlan = plan };

        var requested = new InterpreterRequest
        {
            Keys = options.Keys,
            Protect = options.EnableProtection,
            Reads = options.DeepestLevel > 1 ? beneath : guest,
            ContainedEngine = options.StoredEngine,
            Require = options.SetRequirements(),
            Nesting = options.Nesting,
            ReadsUnder = assignment.HostEntry,
            WrittenFor = assignment.Interpreters,
            DumpTo = dump is null ? null : ProgramDump.Beside(dump, "entered"),
            Fusion = plan
        };

        var outer = Build(requested);

        if (!deep) return new InterpreterFamily(outer, null, null);

        // A method placed at the host's level needs a second member to read the user's program. One member cannot read
        // both.
        var places = false;
        foreach (var level in options.MethodDepths.Values)
            if (level == CompileOptions.HostRunLevel)
                places = true;

        return new InterpreterFamily(
            places
                ? CompileProgramReader(
                    requested with
                    {
                        Reads = guest, ReadsUnder = assignment.Guest,
                        DumpTo = dump is null ? null : ProgramDump.Beside(dump, "surface")
                    },
                    outer)
                : null,
            outer,
            Stack(
                requested with
                {
                    Reads = guest, ReadsUnder = assignment.Guest, WrittenFor = assignment.Inner,
                    DumpTo = dump is null ? null : ProgramDump.Beside(dump, "stacked")
                },
                outer));
    }

    public static DepthInterpreter? CompileProgramReader(InterpreterRequest request, DepthInterpreter? outer)
    {
        if (outer is null) return null;

        var surface = Build(request, CompileOptions.HostRunLevel);

        if (surface.HeapBase != outer.HeapBase
            || surface.HostCall != outer.HostCall
            || surface.FetchCall != outer.FetchCall)
            throw new NotSupportedException(
                "The member reading the program no longer shares the entered one's break and host call indices: break "
                + $"{surface.HeapBase} against {outer.HeapBase}, host call {surface.HostCall} against "
                + $"{outer.HostCall}, fetch {surface.FetchCall} against {outer.FetchCall}. The payload contains only "
                + "its bytes and the rest has to agree.");

        return surface;
    }

    public static DepthInterpreter Build(InterpreterRequest request, int level = 1)
    {
        var keys = request.Keys;
        var protect = request.Protect;
        var reads = request.Reads;
        var carried = request.ContainedEngine;
        var require = request.Require;
        var nesting = request.Nesting;
        var readsUnder = request.ReadsUnder;
        var writtenFor = request.WrittenFor;
        var dumpTo = request.DumpTo;
        var fused = request.Fusion;

        if (level < 1)
            throw new ArgumentOutOfRangeException(
                nameof(level), "A level's interpreter sits at level one or deeper.");

        // The interpreter is generated because a hand written one would reveal every idiom of this compiler in a single
        // artifact.
        var reading = readsUnder ?? Reading.ForLevel(0, 1);
        var module = ModuleDefinition.FromFile(typeof(Bridge).Assembly.Location);
        var (boot, runs) = Builder(module, keys, protect, level, reads, reading);

        module.ManagedEntryPointMethod = boot;

        // Each level gets its own interpreter. Recovering a shared one once would recover it at every level.
        var compile = new CompileOptions
        {
            Keys = keys,
            EnableProtection = protect,
            InstructionSet = InstructionSetSource.Chosen,
            SetLevel = level,
            Nesting = nesting,
            RequiredOperations = require ?? [],
            SelectedMethods = new HashSet<MethodDefinition>(runs) { boot },
            DumpProgramTo = dumpTo,
            FusionPlan = fused ?? FusionPlan.None,
            StoredEngine = carried
        };

        var program = new WholeProgramCompiler(compile).Compile(module);

        // Unselected methods are reported as fallbacks too. Only a fallback of the selected ones is an error.
        var refused = program.Fallbacks
            .Where(f => ReferenceEquals(f.Method, boot) || runs.Any(one => ReferenceEquals(f.Method, one)))
            .ToArray();

        if (refused.Length > 0)
            throw new NotSupportedException(
                $"The interpreter for level {level} did not virtualize whole: "
                + string.Join("; ", refused.Select(f => $"{f.OriginalName}: {f.Reason}")));

        // Leaving the host call unselected turns it into a syscall. The compile chooses its index and the host is given
        // it.
        var hostCall = IndexOf(program, nameof(Bridge.Cross));
        var fetching = IndexOf(program, nameof(Bridge.Fetch));

        return new DepthInterpreter(
            program.Container.Write(writtenFor ?? Reading.OnAVariant(1, 1)),
            compile.Memory.HeapBase + program.StaticCells,
            protect ? keys.ToPortable() : [],
            hostCall,
            fetching);
    }

    private static (MethodDefinition Boot, MethodDefinition[] Runs) Builder(
        ModuleDefinition module, KeySchedule keys, bool protect, int level, EngineDescription reads,
        Reading readsUnder)
    {
        var holder = new TypeDefinition("Levels", $"Level{level}",
            TypeAttributes.Public | TypeAttributes.Abstract | TypeAttributes.Sealed,
            module.CorLibTypeFactory.Object.Type);
        module.TopLevelTypes.Add(holder);

        var seed = protect ? keys.DiversificationSeed : 0;
        // The set is passed in and never rebuilt here. A size mismatch would fault inside the interpreter without any
        // refusal.
        var read = reads.Built();

        var image = HeaderLayout.FromSeed(seed);

        // With several bodies a driver finds the regions and an executor runs each one.
        var bodies = readsUnder.Bodies;
        var resolves = readsUnder.Resolves;
        var first = resolves ? readsUnder.First : 0;
        if (bodies <= 1)
        {
            var only = ShapeBuilder.Generate(
                module, holder, "Run", seed, first, set: read, image: image, resolves: resolves);

            return (ShapeBuilder.Enters(module, holder, "Boot", only, MemoryMap.FromSeed(seed)), [only]);
        }

        var executors = new MethodDefinition[bodies];
        for (var body = 0; body < bodies; body++)
            executors[body] = ShapeBuilder.Generate(
                module, holder, $"Run{body}", seed, first + body, set: read, image: image,
                resolves: resolves, driven: true);

        var drives = ShapeBuilder.Drives(
            module, holder, "Run", seed, first, image, executors, set: read, resolves: resolves);

        return (ShapeBuilder.Enters(module, holder, "Boot", drives, MemoryMap.FromSeed(seed)), [drives, .. executors]);
    }

    /// <summary>Builds the interpreter a level below the outermost runs.</summary>
    public static DepthInterpreter? Stack(InterpreterRequest request, DepthInterpreter? outer)
    {
        if (outer is null) return null;

        // The innermost reads the program itself at any depth of the stack.
        var stacked = Build(request, 2);

        if (stacked.HeapBase != outer.HeapBase
            || stacked.HostCall != outer.HostCall
            || stacked.FetchCall != outer.FetchCall)
            throw new NotSupportedException(
                "A stacked interpreter no longer shares the outermost one's break and host call indices: break "
                + $"{stacked.HeapBase} against {outer.HeapBase}, host call {stacked.HostCall} against "
                + $"{outer.HostCall}, fetch {stacked.FetchCall} against {outer.FetchCall}. The payload contains only "
                + "its bytes and its opcode encoding. The rest has to agree.");

        return stacked;
    }

    private static int IndexOf(ProtectedProgram program, string method)
    {
        foreach (var call in program.Externals.Calls)
            if (call.Value.Reference.MethodName == method
                && call.Value.Reference.DeclaringTypeFullName == typeof(Bridge).FullName)
                return call.Key;

        throw new NotSupportedException(
            $"The interpreter compiled without {method} and a program one level down inside it could not be run.");
    }
}
