using System.Diagnostics;
using System.Diagnostics.Tracing;
using System.Runtime.CompilerServices;

namespace CyutieVM.Core.Vm;

/// <summary>Recovers a build's key material only in a process that has no rewriting framework or profiler.</summary>
public static class InstrumentationGuard
{
    private const string RuntimeEvents = "Microsoft-Windows-DotNETRuntime";

    private static readonly string[] Rewriters =
    [
        "0Harmony", "HarmonyLib", "MonoMod.RuntimeDetour", "MonoMod.Core", "HarmonyXInterop"
    ];

    private static readonly string[] ProfilerVariables =
    [
        "CORECLR_ENABLE_PROFILING", "CORECLR_PROFILER", "COR_ENABLE_PROFILING", "COR_PROFILER",
        "DOTNET_ForceEnc", "COMPlus_ForceEnc", "DOTNET_DiagnosticPorts", "COMPlus_DiagnosticPorts",
        "DOTNET_EnableEventPipe", "COMPlus_EnableEventPipe"
    ];

    /// <summary>The environment variables that a code rewriter sets to zero.</summary>
    private static readonly string[] RewriterVariables = ["DOTNET_EnableWriteXorExecute", "COMPlus_EnableWriteXorExecute"];

    private static IdleListener? _listener;

    /// <summary>Throws if instrumentation is attached.</summary>
    /// <exception cref="NotSupportedException">Occurs when a named rewriter or profiler is present.</exception>
    public static void ThrowIfInstrumented()
    {
        var found = FindName();
        if (found is null)
        {
            if (HasExtraFrames()) throw new NotSupportedException();

            return;
        }

        throw new NotSupportedException(found);
    }

    /// <summary>Recovers the masked key material. The result is correct only in an uninstrumented process.</summary>
    /// <param name="stored">The masked material stored in the artifact.</param>
    /// <param name="mask">The value the build masked it with.</param>
    /// <returns>The key material if no instrumentation is present.</returns>
    /// <exception cref="ArgumentNullException">Occurs when <paramref name="stored" /> is <c>null</c>.</exception>
    public static byte[] Unmask(byte[] stored, long mask)
    {
#if VMGUARDS
        if (stored is null) throw new ArgumentNullException(nameof(stored));
#endif

        var found = FindName();

        // This is derived from the build's mask because a constant would be the same in every artifact.
        var reshaped = unchecked((ulong)mask);
        reshaped ^= reshaped << 13;
        reshaped ^= reshaped >> 7;
        reshaped ^= reshaped << 17;
        reshaped |= 1UL;

        var word = unchecked((ulong)mask)
                   ^ (found is null ? 0UL : HashName(found))
                   ^ (HasExtraFrames() ? reshaped : 0UL);
        var real = new byte[stored.Length];
        for (var i = 0; i < stored.Length; i++)
            real[i] = (byte)(stored[i] ^ (byte)(word >> ((i & 7) * 8)));

        return real;
    }

    private static ulong HashName(string found)
    {
        var word = 0xE5CAD16B9F090AFDUL;
        for (var i = 0; i < found.Length; i++)
            word = unchecked((word ^ found[i]) * 0xCBB843326D81DBF5UL);

        return word | 1UL;
    }

    internal static bool HasExtraFrames()
    {
        if (!RuntimeFeature.IsDynamicCodeSupported) return false;

        return NestedDepth() - CurrentDepth() != 1;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int CurrentDepth()
    {
        return new StackTrace(false).FrameCount;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static int NestedDepth()
    {
        var deep = CurrentDepth();
        if (deep < 0) return deep - 1;

        return deep;
    }

    private static bool IsTraceEnabled()
    {
        _listener ??= new IdleListener();

        // The sources are copied first to keep this method free of a finally block.
        var sources = new List<EventSource>(EventSource.GetSources());
        for (var at = 0; at < sources.Count; at++)
            if (string.Equals(sources[at].Name, RuntimeEvents, StringComparison.Ordinal) && sources[at].IsEnabled())
                return true;

        return false;
    }

    private static string? FindName()
    {
        for (var i = 0; i < ProfilerVariables.Length; i++)
        {
            var value = Environment.GetEnvironmentVariable(ProfilerVariables[i]);
            if (!string.IsNullOrEmpty(value) && !string.Equals(value, "0", StringComparison.Ordinal))
                return ProfilerVariables[i];
        }

        for (var i = 0; i < RewriterVariables.Length; i++)
            if (string.Equals(Environment.GetEnvironmentVariable(RewriterVariables[i]), "0", StringComparison.Ordinal))
                return RewriterVariables[i];

        if (IsTraceEnabled()) return RuntimeEvents;

        // Reading the simple name would create an AssemblyName.
        var loaded = AppDomain.CurrentDomain.GetAssemblies();
        for (var i = 0; i < loaded.Length; i++)
        {
            var name = loaded[i].FullName;
            if (name is null) continue;

            for (var j = 0; j < Rewriters.Length; j++)
                if (name.Length > Rewriters[j].Length
                    && name[Rewriters[j].Length] == ','
                    && name.StartsWith(Rewriters[j], StringComparison.Ordinal))
                    return Rewriters[j];
        }

        return null;
    }

    /// <summary>A listener that enables nothing. Its presence makes the runtime create its event source.</summary>
    private sealed class IdleListener : EventListener
    {
    }
}
