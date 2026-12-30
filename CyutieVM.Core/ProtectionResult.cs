using AsmResolver.DotNet;
using CyutieVM.Core.Compile;
using CyutieVM.Core.Compile.Options;
using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Emit.Keys;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core;

/// <summary>What a caller gets back from protecting a module.</summary>
public sealed class ProtectionResult
{
    private readonly ProtectedProgram _program;

    internal ProtectionResult(ProtectedProgram program)
    {
        _program = program;
        AntiDebug = AntiDebugStatement(program);
        ParserTricks = [.. program.ParserTricks?.Tricks.Select(trick => trick.Name) ?? []];
        Module = program.Module;
        Bytecode = program.Bytecode;
        InjectedNamespace = program.InjectedNamespace;

        List<Diagnostic> diagnostics = [];
        var refused = program.Fallbacks
            .Where(fallback => !program.AddedMethods.Contains(fallback.Method)
                               && !program.UnselectedMethods.Contains(fallback.Method))
            .ToList();
        foreach (var fallback in refused)
            diagnostics.Add(new MethodRefusal(
                fallback.Method, fallback.OriginalName, fallback.RenamedTo, fallback.Reason));
        foreach (var refusal in program.DepthRefusals)
            diagnostics.Add(new LevelRefusal(refusal.Method, refusal.Level, refusal.Reason));
        foreach (var site in program.InjectedGuards.RemainingRaises)
            diagnostics.Add(new RemainingRaise(site));
        if (program.SecretStrength is { } strength && (strength.IsBelowClaim || strength.Repeats))
            diagnostics.Add(new WeakSecret(strength));

        Diagnostics = diagnostics;
        Report = new ProtectionReport(
            program.MethodsVirtualized,
            program.Fallbacks.Count - program.AddedMethods.Count - program.UnselectedMethods.Count,
            program.UnselectedMethods.Count,
            program.Bytecode.Length,
            program.SecretRegions,
            program.SecretStrength,
            program.Engine?.Types ?? 0,
            ApiNames(program.Engine),
            program.Engine?.Crossed.Declared ?? 0,
            program.Engine?.Crossed.ReachedCount ?? 0,
            Refusing(program.Engine),
            program.Engine?.Crossed.Entries ?? 0,
            ProtectionExposure.Of(program, [.. refused.Select(fallback => fallback.Method)]))
        {
            ImageReaders = program.Engine?.Reading?.Count ?? 0,
            LateRoutines = program.Engine?.Reading?.Late?.Count ?? 0,
            LoopsUnrolled = program.Copies.Unrolled,
            LoopsCopied = program.Copies.Copied,
            Paths = program.Copies.Paths,
            QuietImageReaders = program.Engine?.Reading?.NumberSites ?? 0,
            FormedValues = program.FormedBelow + (program.Engine?.FormedValues ?? 0)
        };
    }

    /// <summary>Gets the protected module ready to be written.</summary>
    public ModuleDefinition Module { get; }

    /// <summary>Gets the protected program as the machine's own bytecode.</summary>
    public byte[] Bytecode { get; }

    /// <summary>Gets the namespace of this build's copy of the runtime.</summary>
    public string InjectedNamespace { get; }

    /// <summary>Gets everything the compiler declined or noticed.</summary>
    public IReadOnlyList<Diagnostic> Diagnostics { get; }

    /// <summary>Gets the numbers of the run.</summary>
    public ProtectionReport Report { get; }

    /// <summary>
    ///     Gets the anti-debug readers and where they are called. The list is empty when anti-debug is off.
    /// </summary>
    public IReadOnlyList<string> AntiDebug { get; }

    /// <summary>Gets the names of the parser tricks the written assembly uses.</summary>
    public IReadOnlyList<string> ParserTricks { get; }

    /// <summary>Writes the protected assembly to a file.</summary>
    /// <param name="path">The path to write the assembly to.</param>
    /// <exception cref="ArgumentNullException">Occurs when <paramref name="path" /> is <c>null</c>.</exception>
    public void Write(string path)
    {
        if (path is null) throw new ArgumentNullException(nameof(path));

        using var stream = File.Create(path);
        Write(stream);
    }

    /// <summary>Writes the protected assembly to a stream.</summary>
    /// <param name="stream">The stream to write the assembly to.</param>
    /// <exception cref="ArgumentNullException">Occurs when <paramref name="stream" /> is <c>null</c>.</exception>
    public void Write(Stream stream)
    {
        if (stream is null) throw new ArgumentNullException(nameof(stream));

        _program.Write(stream);
    }

    private static IReadOnlyList<string> AntiDebugStatement(ProtectedProgram program)
    {
        List<string> stated = [];
        if (program.Engine?.Reading?.Watches is { } watches && watches.Kinds.Any())
            stated.Add(
                $"the engine looks at its process in {watches.Looks} places for "
                + string.Join(", ", watches.Kinds.Select(watch => NameOf(watch, watches))));

        if (program.AntiDebugInjected is { } injected)
        {
            stated.Add($"readers {AntiDebugNames.Text(injected.Readers)} called at {injected.Sites} sites");
            if (injected.Traps > 0) stated.Add($"{injected.Traps} traps give wrong numbers for a few inputs");
            stated.AddRange(injected.Notes);
        }
        else if (program.WantsAntiDebug)
        {
            if (stated.Count == 0)
                stated.Add("nothing was added: the engine of this build does not look at its process");

            stated.Add("no readers in the program because none of its numbers reaches only data");
        }

        return stated;
    }

    private static string NameOf(ProcessWatch watch, WatchReadings watches)
    {
        return watch switch
        {
            ProcessWatch.Opened => $"changed code in {watches.Watched} of {watches.Routines} routines",
            ProcessWatch.Started => "start variables",
            ProcessWatch.Attached => "a debugger",
            ProcessWatch.Mapped => "memory without a name that runs",
            ProcessWatch.Compiler => "a hooked compiler",
            ProcessWatch.Breakpoints => "breakpoints of the processor",
            _ => "other assemblies"
        };
    }

    private static IReadOnlyList<string> ApiNames(EngineApis? engine)
    {
        if (engine is null) return [];

        List<string> served = [];
        foreach (var requirement in engine.Description.Set.Members)
        {
            served.Add(
                engine.Description.Forms.TryGetValue(requirement, out var chosen)
                    ? $"{requirement}: {chosen.Form}"
                    : $"{requirement}: none");

            if (requirement == Requirement.Program && engine.Description.FastProgram is { } fast)
                served.Add($"{requirement} for hot code: {fast.Form}");
        }

        return served;
    }

    private static IReadOnlyList<string> Refusing(EngineApis? engine)
    {
        if (engine is null) return [];

        List<string> refusing = [];
        foreach (var (reason, times) in engine.Crossed.Refused) refusing.Add($"{times}x {reason}");

        return refusing;
    }
}
