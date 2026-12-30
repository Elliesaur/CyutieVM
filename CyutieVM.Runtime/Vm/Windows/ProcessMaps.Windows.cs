namespace CyutieVM.Core.Vm;

public sealed unsafe partial class ProcessMaps
{
    /// <summary>The name prefix of a library that is in memory but not in the loader's list.</summary>
    private const string Unlisted = "*";

    private const string Queries = "VirtualQuery";

    private const string Names = "GetModuleFileNameW";

    private const string MappedNames = "K32GetMappedFileNameW";

    /// <summary>The prefix of a path that Windows takes literally.</summary>
    private const string Literal = @"\\?\";

    private const int Longest = 1 << 10;

    /// <summary>The pseudo handle of this process.</summary>
    private const nint Own = -1;

    /// <summary>
    ///     The words Windows returns about a piece of memory. They give its start, its allocation start, its size, its
    ///     use and its kind.
    /// </summary>
    private const int Words = 6;
    private const int BaseAt = 1;
    private const int SizeAt = 3;
    private const int UseAt = 4;
    private const int KindAt = 5;

    /// <summary>The state value of committed memory and the type value of a library.</summary>
    private const int Committed = 0x1000;
    private const int Library = 0x1000000;

    /// <summary>Page protection bits. The first touch of a guarded page removes the guard.</summary>
    private const int Read = 0x02;
    private const int Written = 0x04 | 0x08;
    private const int Run = 0x10;
    private const int RunRead = 0x20;
    private const int RunWritten = 0x40 | 0x80;
    private const int Guarded = 0x100;

    /// <summary>Returns the first piece of a library or a negative number if there is none.</summary>
    /// <param name="name">The name of its file.</param>
    public int FindLibrary(string name)
    {
        for (var piece = 0; piece < _names.Length; piece++)
            if (_names[piece].EndsWith('\\' + name, StringComparison.OrdinalIgnoreCase))
                return piece;

        return -1;
    }

    private void Ask()
    {
        var query = (delegate* unmanaged<long, long*, nint, nint>)WindowsFunctions.Find(Queries);
        List<long> starts = [];
        List<long> ends = [];
        List<long> offsets = [];
        List<string> rights = [];
        List<string> names = [];
        var told = stackalloc long[Words];
        long named = 0;
        var name = string.Empty;
        for (long at = 0; query(at, told, Words * sizeof(long)) != 0; at = told[0] + told[SizeAt])
        {
            if ((int)told[UseAt] != Committed) continue;

            var isLibrary = (int)told[KindAt] == Library;
            if (isLibrary && told[BaseAt] != named)
            {
                named = told[BaseAt];
                name = NameOfLibrary(named);
            }

            starts.Add(told[0]);
            ends.Add(told[0] + told[SizeAt]);
            offsets.Add(told[0] - told[BaseAt]);
            rights.Add(RightsOf((int)(told[UseAt] >> 32)));
            names.Add(isLibrary ? name : string.Empty);
        }

        _starts = starts.ToArray();
        _ends = ends.ToArray();
        _offsets = offsets.ToArray();
        _rights = rights.ToArray();
        _names = names.ToArray();
    }

    private static string NameOfLibrary(long start)
    {
        var held = stackalloc char[Longest];
        var listed = (delegate* unmanaged<long, char*, int, int>)WindowsFunctions.Find(Names);
        var length = listed(start, held, Longest);
        if (length > 0)
        {
            var path = new string(held, 0, length);

            return path.StartsWith(Literal, StringComparison.Ordinal) ? path.Substring(Literal.Length) : path;
        }

        var mapped = (delegate* unmanaged<nint, long, char*, int, int>)WindowsFunctions.Find(MappedNames);

        return Unlisted + new string(held, 0, mapped(Own, start, held, Longest));
    }

    private static string RightsOf(int bits)
    {
        if ((bits & Guarded) != 0) return string.Empty;
        if ((bits & RunWritten) != 0) return "rwx";
        if ((bits & RunRead) != 0) return "rx";
        if ((bits & Written) != 0) return "rw";
        if ((bits & Read) != 0) return "r";

        return (bits & Run) != 0 ? "x" : string.Empty;
    }
}
