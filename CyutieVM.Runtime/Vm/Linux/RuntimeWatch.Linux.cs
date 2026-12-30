using System.Text;

namespace CyutieVM.Core.Vm;

public static unsafe partial class RuntimeWatch
{
    private const int Start = 1 << 11;

    private const string Threads = "/proc/self/task";

    private const string Status = "/status";

    /// <summary>
    ///     The start of the tracer line. The newline keeps a thread name with the same words from matching.
    /// </summary>
    private const string Tracer = "\nTracerPid:\t";

    private const string Parent = "\nPPid:\t";

    private const string Processes = "/proc/";

    private const string Personality = "/proc/self/personality";

    private const string StartedWith = "/proc/self/environ";

    private const string Maps = "/proc/self/maps";

    private const string Randomises = "/proc/sys/kernel/randomize_va_space";

    /// <summary>
    ///     The start of the program's line and the end of the stack's line in a process without randomised addresses.
    /// </summary>
    private const string FixedProgram = "555555554000-";

    private const string FixedStack = "-7ffffffff000 ";

    private const string Stack = "[stack]";

    private const string Traced = "[uprobes]";

    /// <summary>The bit of a process whose addresses are the same in every run.</summary>
    private const long FixedAddresses = 0x0040000;

    internal static ulong CountTraced()
    {
        // A debugger attaches to each thread separately and may skip the first one.
        var found = 0UL;
        foreach (var thread in ListThreads())
        {
            var tracer = Numbered(ReadStart(thread + Status), Tracer);
            if (tracer != 0 && !IsHelper(tracer)) found++;
        }

        return found;
    }

    // The kernel keeps the starting values even if the process deletes them.
    private static ulong CountStarted(long[] names)
    {
        var found = 0UL;
        foreach (var one in KernelFiles.ReadText(StartedWith).Split('\0'))
        {
            var end = one.IndexOf('=');
            if (end > 0 && IsSet(one.Substring(end + 1)) && IsVariable(one.Substring(0, end), names)) found++;
        }

        return found;
    }

    // The runtime names the memory it compiles into. The kernel names the memory it places for code that somebody
    // traces.
    private static bool IsUnnamed(ProcessMaps maps, int piece)
    {
        return maps.NameOf(piece).Length == 0 || maps.NameOf(piece) == Traced || maps.Allows(piece, 'w');
    }

    // A running process can clear this flag but its addresses stay where they are.
    private static bool HasFixedAddresses()
    {
        var personality = KernelFiles.ReadText(Personality).Trim();
        if (personality.Length > 0 && (Convert.ToInt64(personality, 16) & FixedAddresses) != 0) return true;

        // A machine may randomise nothing for anybody.
        if (KernelFiles.ReadText(Randomises).Trim() == "0") return false;

        if (!ReadStart(Maps).StartsWith(FixedProgram, StringComparison.Ordinal)) return false;

        foreach (var line in KernelFiles.ReadText(Maps).Split('\n'))
            if (line.EndsWith(Stack, StringComparison.Ordinal) && line.Contains(FixedStack, StringComparison.Ordinal))
                return true;

        return false;
    }

    // A child of this process briefly traces a thread to take its breakpoints. Nobody traces once it has ended.
    private static bool IsHelper(int tracer)
    {
        var status = ReadStart(Processes + tracer + Status);

        return status.Length == 0 || Numbered(status, Parent) == Environment.ProcessId;
    }

    // Returns the number after the start of a status line or zero if there is none.
    private static int Numbered(string status, string line)
    {
        var at = status.IndexOf(line, StringComparison.Ordinal);
        if (at < 0) return 0;

        var end = status.IndexOf('\n', at + line.Length);

        return end >= 0 && int.TryParse(status.AsSpan(at + line.Length, end - at - line.Length), out var number)
            ? number
            : 0;
    }

    /// <summary>Returns the start of a file or an empty string if it cannot be read.</summary>
    private static string ReadStart(string path)
    {
        try
        {
            using var file = File.OpenHandle(path);
            var held = new byte[Start];
            var length = RandomAccess.Read(file, held, 0);

            return Encoding.ASCII.GetString(held, 0, length);
        }
        catch (Exception)
        {
            return string.Empty;
        }
    }

    private static string[] ListThreads()
    {
        try
        {
            return Directory.Exists(Threads) ? Directory.GetDirectories(Threads) : [];
        }
        catch (Exception)
        {
            return [];
        }
    }
}
