namespace CyutieVM.Core.Vm;

/// <summary>
///     Remembers which pages of a library Windows shares between processes. A page that is written to becomes private
///     to this process and stays private when its old content is put back.
/// </summary>
public static unsafe class SharedPages
{
    private const string Asks = "K32QueryWorkingSetEx";

    /// <summary>The pseudo handle of this process.</summary>
    private const nint Own = -1;

    /// <summary>
    ///     Windows describes a page in two words. The first is the address and the second has the bits for present and
    ///     shared.
    /// </summary>
    private const int Words = 2;
    private const long Present = 1;
    private const long Shared = 1 << 15;

    /// <summary>The last answer of Windows for each piece of memory by its first address.</summary>
    private static Dictionary<long, long[]>? _pieces;

    /// <summary>Determines whether a page that was shared at an earlier look is not any more.</summary>
    /// <param name="start">The first address of a piece of memory.</param>
    /// <param name="end">The first address past it.</param>
    /// <exception cref="IOException">Occurs when Windows does not tell.</exception>
    public static bool IsCopied(long start, long end)
    {
        var pieces = _pieces ?? Interlocked.CompareExchange(ref _pieces, [], null) ?? _pieces;
        lock (pieces)
        {
            var count = (int)((end - start) / Environment.SystemPageSize);
            if (!pieces.TryGetValue(start, out var last) || last.Length != count * Words)
                pieces[start] = last = ListPages(start, count);

            var told = last.AsSpan().ToArray();
            var asks = (delegate* unmanaged<nint, long*, int, int>)WindowsFunctions.Find(Asks);
            fixed (long* held = told)
                if (asks(Own, held, told.Length * sizeof(long)) == 0)
                    throw new IOException();

            // The answers are compared as a whole first because they rarely change. A loop over every page would take
            // seconds in an engine that runs inside another one.
            if (told.AsSpan().SequenceEqual(last)) return false;

            for (var at = 1; at < told.Length; at += Words)
                if ((told[at] & Present) == 0) told[at] = last[at];
                else if ((told[at] & Shared) == 0 && (last[at] & Shared) != 0) return true;

            pieces[start] = told;
        }

        return false;
    }

    private static long[] ListPages(long start, int count)
    {
        var pages = new long[count * Words];
        for (var page = 0; page < count; page++) pages[page * Words] = start + (long)page * Environment.SystemPageSize;

        return pages;
    }
}
