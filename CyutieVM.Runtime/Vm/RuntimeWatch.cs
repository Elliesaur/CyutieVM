using System.Collections;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;

namespace CyutieVM.Core.Vm;

/// <summary>
///     Looks for interference with the process. Each look mixes its finding into a hash and the finding is zero without
///     interference.
/// </summary>
public static unsafe partial class RuntimeWatch
{
    private const string Resources = ".resources";

    /// <summary>Returns a hash with one more value in it.</summary>
    public static ulong Mix(ulong hash, ulong value)
    {
        hash = unchecked((hash ^ value) * 0xD6E8FEB86659FD93UL);

        return hash ^ (hash >> 29);
    }

    /// <summary>
    ///     Looks for methods that start with code the runtime's compiler does not write and for methods that run
    ///     another method's code.
    /// </summary>
    public static ulong Opened(
        ulong hash, RuntimeMethodHandle first, RuntimeMethodHandle second, RuntimeMethodHandle third,
        RuntimeMethodHandle fourth)
    {
        hash = Mix(Mix(hash, Leaves(first)), Changed(second));

        return Mix(Mix(hash, Changed(third)), Changed(fourth));
    }

    /// <summary>
    ///     Looks at how code starts as <see cref="Opened" /> does. It finds nothing on a processor whose code it cannot
    ///     read.
    /// </summary>
    public static ulong OpenedOnX64(
        ulong hash, RuntimeMethodHandle first, RuntimeMethodHandle second, RuntimeMethodHandle third,
        RuntimeMethodHandle fourth)
    {
        if (RuntimeInformation.ProcessArchitecture != Architecture.X64) return Mix(Mix(Mix(Mix(hash, 0), 0), 0), 0);

        hash = Mix(Mix(hash, Leaves(first)), Leaves(second));

        return Mix(Mix(hash, Leaves(third)), Leaves(fourth));
    }

    /// <summary>Looks for a current or deleted environment variable that loads a profiler or a hook.</summary>
    public static ulong Started(ulong hash, long[] names)
    {
        var found = 0UL;
        foreach (DictionaryEntry one in Environment.GetEnvironmentVariables())
            if (IsSet(one.Value as string) && IsVariable((string)one.Key, names))
                found++;

        return Mix(hash, OperatingSystem.IsWindows() ? found : found + CountStarted(names));
    }

    /// <summary>
    ///     Looks for a debugger. On Linux it also looks for the fixed addresses a debugger starts a process with.
    /// </summary>
    public static ulong Attached(ulong hash)
    {
        var found = Debugger.IsAttached ? 1UL : 0UL;
        if (OperatingSystem.IsWindows() ? IsDebugged() : HasFixedAddresses()) found++;

        return Mix(hash, OperatingSystem.IsWindows() ? found : found + CountTraced());
    }

    /// <summary>Looks for an assembly that is neither the framework's nor one the program is known to use.</summary>
    public static ulong Loaded(ulong hash, long[] names)
    {
        // A single file program reports no assembly location.
        var framework = Path.GetDirectoryName(typeof(object).Assembly.Location);
        if (string.IsNullOrEmpty(framework)) return Mix(hash, 0);

        var found = 0UL;
        foreach (var loaded in AppDomain.CurrentDomain.GetAssemblies())
        {
            if (loaded.IsDynamic) continue;

            // Other frameworks are in folders with the same grandparent as the folder of the main one.
            var folder = Path.GetDirectoryName(loaded.Location);
            if (folder == framework || (Above(folder) is { } shared && shared == Above(framework))) continue;

            var name = loaded.GetName().Name ?? string.Empty;
            if (name.EndsWith(Resources, StringComparison.Ordinal))
                name = name.Substring(0, name.Length - Resources.Length);
            if (!IsNamed(name, names)) found++;
        }

        return Mix(hash, found);
    }

    /// <summary>Looks for executable memory that neither the system nor the runtime made in the ordinary way.</summary>
    public static ulong Mapped(ulong hash)
    {
        var maps = new ProcessMaps();
        var found = 0UL;
        for (var piece = 0; piece < maps.Count; piece++)
            if (maps.Allows(piece, 'x')
                && (OperatingSystem.IsWindows() ? IsUnlisted(maps, piece) : IsUnnamed(maps, piece)))
                found++;

        return Mix(hash, found);
    }

    private static string? Above(string? folder)
    {
        return Path.GetDirectoryName(Path.GetDirectoryName(folder));
    }

    private static bool IsSet(string? value)
    {
        return !string.IsNullOrEmpty(value) && value != "0";
    }

    // Variable names are not case sensitive on Windows.
    private static bool IsVariable(string name, long[] names)
    {
        return IsNamed(name.ToUpperInvariant(), names);
    }

    private static bool IsNamed(string name, long[] names)
    {
        var hash = 0UL;
        foreach (var letter in name) hash = Mix(hash, letter);

        return Array.IndexOf(names, (long)hash) >= 0;
    }
}
