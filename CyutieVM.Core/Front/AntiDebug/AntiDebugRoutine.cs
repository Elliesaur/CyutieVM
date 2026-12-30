using System.Reflection;

namespace CyutieVM.Core.Front.AntiDebug;

/// <summary>Inspects the process of an anti-debug artifact and adjusts the poison values.</summary>
internal static class AntiDebugRoutine
{
    private static long _first;
    private static long _second;
    private static long _third;
    private static long _fourth;
    private static long _fifth;
    private static long _sixth;
    private static long _calls;
    private static long _next;
    private static long _skipped;
    private static bool _read;
    private static bool _prepared;

    /// <summary>Runs a reading pass when the back-off allows one.</summary>
    public static void Run(int word, long salt)
    {
        _calls++;
        if (_calls < _next) return;

        var spacing = Spacing();
        _next = spacing == 0 || _calls < spacing ? _calls * 2 : _calls + spacing;

        var readers = Readers();
        var mix = unchecked(salt * Odd());

        if (!_read)
        {
            _read = true;

            // Each variable folds as c * (c - 48) for its first character c. The result is zero when it is unset. The
            // inverted write and execute switches fold as one only when set to zero.
            if ((readers & 4) != 0)
                for (var group = 0; group < Groups; group++)
                {
                    var first = group * 6;
                    var firsts = AntiDebugServices.ReadEnvironment(
                        Probing(),
                        Probe(first),
                        Probe(first + 1),
                        Probe(first + 2),
                        Probe(first + 3),
                        Probe(first + 4),
                        Probe(first + 5));

                    for (var at = 0; at < 6; at++)
                    {
                        var held = (firsts >> (8 * at)) & 255;
                        var residue = group != 1 || at < 4 ? held * (held - 48) : held == 48 ? 1 : 0;
                        Fold(4, residue, mix, word);
                    }
                }

            if ((readers & 8) != 0)
            {
                var table = AntiDebugServices.GetTableAddress();
                var marked = table == 0 ? Marker() : AntiDebugServices.Read(table + 248) - Marker();
                Fold(8, marked, mix, word);

                if (table != 0)
                {
                    var gap = AntiDebugServices.Fold(table) - AntiDebugServices.Read(table + 8);
                    Fold(8, gap, mix, word);
                }

                // This must be read after the table to count any copy loaded to serve it. A clean run has one copy, one
                // entry and a file hash equal to the one in the table. The expected values are removed here.
                if (table != 0)
                {
                    var copies = Copies();
                    var entered = Entered() | (1L - Executable());
                    var filed = AntiDebugServices.HashFileRanges(Running().Location.ToCharArray(), table);
                    var placed = unchecked(
                        copies - entered + Elsewhere() + filed - AntiDebugServices.Read(table + 8));
                    Fold(8, placed, mix, word);
                }
            }

            if ((readers & 64) != 0)
            {
                var banded = AntiDebugServices.CheckAddressBand();
                Fold(64, banded, mix, word);
            }

            // The service returns the reported and the correct instruction sets in the two halves of one value. They
            // are compared here.
            if ((readers & 128) != 0)
            {
                var cpu = AntiDebugServices.CheckCpu(salt);
                var wrong = (cpu ^ (cpu >> 32)) & 0xFFFFFFFFL;
                Fold(128, wrong, mix, word);
            }
        }

        if ((readers & 2) != 0)
        {
            var enabled = AntiDebugServices.CheckTracing();
            Fold(2, enabled, mix, word);
        }

        if ((readers & 16) != 0)
        {
            // Only the presence of a tracer is folded because its process number differs on every run.
            var tracer = AntiDebugServices.CheckDebugger();
            var traced = (long)((ulong)(tracer | -tracer) >> 63);
            Fold(16, traced, mix, word);
        }

        if ((readers & 32) != 0)
        {
            // Under another executor the same IL leaves no return address of its own in front of the frame it calls.
            var executed = AntiDebugServices.CheckExecutor();
            Fold(32, executed, mix, word);
        }

        if ((readers & 1) == 0) return;

        // A side that is not x64 or cannot compile has its bit set and is skipped.
        if (!_prepared)
        {
            _prepared = true;
            _skipped = AntiDebugServices.Prepare();
        }

        // Each side reports the jumps followed in front of its body and the class of where it stopped. A detour or
        // breakpoint on one side alone makes the pair differ. The jump target changes every run and is never read.
        var pairs = AntiDebugServices.Pairs();
        var openings = 0L;
        for (var pair = 0; pair < pairs && pair < 64; pair++)
        {
            if (pair % 6 == 0) openings = AntiDebugServices.Openings(2 * pair);
            if (((_skipped >> pair) & 1) != 0) continue;

            var shift = 10 * (pair % 6);
            var opening = ((openings >> shift) & 31) ^ ((openings >> (shift + 5)) & 31);
            Fold(1, opening, mix, word);
        }
    }

    // Adds what a reader found to the words. A clean machine gives zero. The last two words only steer the traps.
    private static void Fold(int reader, long found, long mix, int word)
    {
        var moved = unchecked(found * mix);
        var second = 7 + 16 * (word & 3);
        if ((Quiet() & reader) != 0)
        {
            _fifth = unchecked(_fifth + moved);
            _sixth = unchecked(_sixth + ((moved << second) | (long)((ulong)moved >> (64 - second))));

            return;
        }

        var third = (second + 13) & 63;
        var fourth = (second + 29) & 63;
        _first = unchecked(_first + moved);
        _second = unchecked(_second + ((moved << second) | (long)((ulong)moved >> (64 - second))));
        _third = unchecked(_third + ((moved << third) | (long)((ulong)moved >> (64 - third))));
        _fourth = unchecked(_fourth + ((moved << fourth) | (long)((ulong)moved >> (64 - fourth))));
    }

    private static Assembly Running()
    {
        return MethodBase.GetCurrentMethod()!.Module.Assembly;
    }

    private static long Copies()
    {
        var name = Running().GetName();
        var copies = 0L;
        foreach (var loaded in AppDomain.CurrentDomain.GetAssemblies())
            if (AssemblyName.ReferenceMatchesDefinition(loaded.GetName(), name))
                copies++;

        return copies;
    }

    private static long Elsewhere()
    {
        var running = Running().Location;
        if (running.Length == 0) return 0;

        var home = Path.GetDirectoryName(running) ?? "";
        if (home.Length == 0) return 0;

        var framework = Path.GetDirectoryName(typeof(object).Assembly.Location) ?? "";
        var key = Probing();
        var allowance = Allowance();
        var elsewhere = 0L;
        foreach (var loaded in AppDomain.CurrentDomain.GetAssemblies())
        {
            var where = loaded.Location;
            if (where.Length == 0) continue;

            var folder = Path.GetDirectoryName(where) ?? "";
            if (folder.Length == 0) continue;
            if (framework.Length > 0 && string.Equals(folder, framework, StringComparison.Ordinal)) continue;

            if (allowance == 0)
            {
                if (!string.Equals(folder, home, StringComparison.Ordinal)) elsewhere++;

                continue;
            }

            if (loaded.GetName().Name is not { Length: > 0 } named)
            {
                elsewhere++;

                continue;
            }

            var digest = AntiDebugServices.HashName(named.ToCharArray(), key);
            var stated = false;
            for (var at = 0; at < allowance; at++)
                if (Allowed(at) == digest)
                {
                    stated = true;

                    break;
                }

            if (!stated) elsewhere++;
        }

        return elsewhere;
    }

    private static long Entered()
    {
        return Running().Equals(Assembly.GetEntryAssembly()) ? 1 : 0;
    }

    private const int Groups = 4;

    private static long Probe(int at)
    {
        return 0;
    }

    private static long Probing()
    {
        return 0;
    }

    private static long Allowed(int at)
    {
        return 0;
    }

    private static int Allowance()
    {
        return 0;
    }

    private static int Readers()
    {
        return 31;
    }

    private static int Quiet()
    {
        return 0;
    }

    private static long Spacing()
    {
        return 0;
    }

    private static long Marker()
    {
        return 0;
    }

    private static int Executable()
    {
        return 0;
    }

    private static long Odd()
    {
        return 1;
    }
}
