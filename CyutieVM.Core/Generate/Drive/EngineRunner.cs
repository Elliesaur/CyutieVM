using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using AsmResolver.DotNet;
using CyutieVM.Core.Compile;
using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Emit.Host;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Lift;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Providers.Boundary;
using CyutieVM.Core.Generate.Providers.Suspension;
using CyutieVM.Core.Generate.Requirements;
using CyutieVM.Core.Compile.Injection;

namespace CyutieVM.Core.Generate.Drive;

/// <summary>Runs one generated engine from a file of its own. The file is deleted on disposal.</summary>
internal sealed class EngineRunner : IDisposable
{
    private const string EngineNamespace = "Driven";

    private const int Frames = 8;

    private const BindingFlags Declared =
        BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;

    private readonly MethodInfo? _entry;
    private readonly Type? _holder;
    private readonly Dictionary<int, IReadOnlyDictionary<MeaningValue, ValuePlacement>> _placed;
    private readonly Dictionary<string, string> _declared = new(StringComparer.Ordinal);

    private EngineRunner(
        FormDescription description,
        EngineApis seams,
        Dictionary<int, IReadOnlyDictionary<MeaningValue, ValuePlacement>> placed,
        string written,
        MethodInfo? entry)
    {
        Description = description;
        Apis = seams;
        AssemblyPath = written;
        _placed = placed;
        _entry = entry;
        _holder = entry?.DeclaringType;

        foreach (var (routine, member) in seams.ModuleNames) _declared[member] = routine;
    }

    public FormDescription Description { get; }

    /// <summary>Gets the APIs each requirement's reader published and the drive's result.</summary>
    public EngineApis Apis { get; }

    public string AssemblyPath { get; }

    public static EngineRunner Of(DriveRequest request)
    {
        foreach (var program in request.Programs) program.AssertFormFree();

        var options = new CompileOptions();
        var facts = ProgramFacts.Scan(request.Programs, Boundaries.Services);
        var set = RequirementSet.Derive(facts, options, FaultChains.Raised);
        var catalog = new FormCatalog(FormCatalog.Providers);
        var composer = new FormComposer(catalog);
        var description = composer.Draw(set, request.Seed);
        composer.Check(description);

        var run = new SlotRun(0, Math.Max(1, request.Variant));
        var longest = run.Count;
        foreach (var program in request.Programs)
            longest = Math.Max(longest, program.Operations.Count);

        var module = Holding(request.Name);
        var resolved = Stops(request.Programs)
            ? HostSuspension.DeclaredIn(module, EngineNamespace)
            : new Dictionary<string, IMethodDescriptor>();

        var seams = new EngineEmitter(catalog).Emit(
            new EngineEmission
            {
                Module = module,
                Namespace = EngineNamespace,
                Description = description,
                Run = run,
                Variant = VariantAssignment.Choose(request.Seed, run, longest),
                WorkFactor = request.WorkFactor,
                Naming = request.Seed,
                NameGenerator = NameGenerator.Meaningless,
                Seed = request.Seed,

                Starts = 0,
                Programs = request.Programs,
                Reached = HostPrograms.Of(request.Programs, facts.Reached),
                Resolved = resolved
            },
            options.Keys,

            // The engine runs in this uninstrumented process and no protection is requested over the bodies it reads.
            InstrumentationResponse.Ignored,
            null);

        Dictionary<int, IReadOnlyDictionary<MeaningValue, ValuePlacement>> placed = [];
        foreach (var program in request.Programs)
            placed[program.Id] = MeaningPlacement.Place(program, description, catalog);

        var into = Directory.CreateTempSubdirectory("cyutievm-drive");
        var written = Path.Combine(into.FullName, request.Name + ".dll");
        File.WriteAllBytes(
            written, ProtectedImage.Create(module, null, seams.Reading, seams.NameSlots, null));

        return new EngineRunner(description, seams, placed, written, Resolved(written, seams));
    }

    /// <summary>Runs the entry and returns the result or the fault that left the engine.</summary>
    public DriveResult Enter(IReadOnlyList<ulong> given)
    {
        if (_entry is null)
            return DriveResult.Raising("the drive wrote no entry and nothing runs a program");

        object[] stated = new object[given.Count];
        for (var at = 0; at < given.Count; at++) stated[at] = given[at];

        try
        {
            return DriveResult.Of((ulong)_entry.Invoke(null, stated)!);
        }
        catch (Exception thrown) when (thrown is TargetInvocationException or TargetParameterCountException
                                           or InvalidCastException or NullReferenceException
                                           or BadImageFormatException or TypeInitializationException)
        {
            return DriveResult.Raising(Left(thrown));
        }
    }

    /// <summary>Resumes a stopped activation through the face a framework would use.</summary>
    public string? Resumes(ulong named)
    {
        if (Shape(Suspensions.ResumedThroughRoutine, named) is not { } shape)
            return "the engine provides no face through which a stopped activation continues";

        if (shape is not IAsyncStateMachine machine)
            return $"the resumption face is a {shape.GetType().Name} that no framework resumes";

        machine.MoveNext();

        return null;
    }

    /// <summary>Returns what resumed programs reported last and how many reports there were.</summary>
    public (ulong Result, int Count) Reported()
    {
        var holder = _holder?.Assembly.GetType($"{EngineNamespace}.{HostSuspension.HolderName}", throwOnError: true)
                     ?? throw new EmissionException("The drive wrote no entry and nothing reports a result.");

        return ((ulong)holder.GetField(HostSuspension.ResultField)!.GetValue(null)!,
            (int)holder.GetField(HostSuspension.CountField)!.GetValue(null)!);
    }

    public IReadOnlyDictionary<MeaningValue, ValuePlacement> PlacementsOf(int program)
    {
        return _placed.TryGetValue(program, out var placed)
            ? placed
            : throw new EmissionException($"Program {program} was not one this engine was written for.");
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(Path.GetDirectoryName(AssemblyPath)!, recursive: true);
        }
        catch (Exception kept) when (kept is IOException or UnauthorizedAccessException)
        {
            // Windows keeps the file of a loaded assembly open until the process ends.
        }
    }

    private object? Shape(string routine, ulong named)
    {
        if (_holder is null || !Apis.ModuleNames.TryGetValue(routine, out var member)) return null;

        return _holder.GetMethod(member, Declared)?.Invoke(null, [named]);
    }

    private static bool Stops(IReadOnlyList<MeaningProgram> programs)
    {
        foreach (var program in programs)
            foreach (var operation in program.Operations)
                if (operation.Effect is MeaningEffect.Suspend)
                    return true;

        return false;
    }

    private static ModuleDefinition Holding(string named)
    {
        var module = new ModuleDefinition(named + ".dll", KnownCorLibs.SystemRuntime_v10_0_0_0);
        var assembly = new AssemblyDefinition(named, new Version(1, 0, 0, 0));
        assembly.Modules.Add(module);
        new RuntimeContext(DotNetRuntimeInfo.NetCoreApp(10, 0)).AddAssembly(assembly);

        return module;
    }

    private static MethodInfo? Resolved(string written, EngineApis seams)
    {
        if (seams.Entry is not { } entry) return null;

        var holder = entry.DeclaringType?.FullName
                     ?? throw new EmissionException("The entry belongs to no type and nothing resolves it.");

        var loaded = Assembly.LoadFrom(written);
        var type = loaded.GetType(holder)
                   ?? throw new EmissionException($"The written assembly has no type named {holder}.");

        return type.GetMethod(entry.Name?.ToString() ?? string.Empty, Declared)
               ?? throw new EmissionException($"{holder} has no entry named {entry.Name}.");
    }

    private string Left(Exception thrown)
    {
        var left = thrown is TargetInvocationException { InnerException: { } inner } ? inner : thrown;
        var walk = new StackTrace(left, false);
        List<string> frames = [];
        for (var at = 0; at < walk.FrameCount && frames.Count < Frames; at++)
        {
            if (walk.GetFrame(at)?.GetMethod() is not { Name: { } member } frame) continue;

            var holder = frame.DeclaringType?.Name ?? "nothing";
            frames.Add(_declared.TryGetValue(member, out var routine) ? routine : $"{holder}.{member}");
        }

        var where = frames.Count == 0 ? "a frame no walk reports" : string.Join(" from ", frames);

        return $"{left.GetType().Name}: {left.Message} in {where}";
    }
}
