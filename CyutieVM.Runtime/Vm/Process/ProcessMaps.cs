namespace CyutieVM.Core.Vm;

/// <summary>Represents the memory of this process as the system lists it.</summary>
public sealed partial class ProcessMaps
{
    private long[] _starts = [];
    private long[] _ends = [];
    private long[] _offsets = [];
    private string[] _rights = [];
    private string[] _names = [];

    /// <summary>Reads the list.</summary>
    /// <exception cref="IOException">Occurs when the system does not allow reading it.</exception>
    public ProcessMaps()
    {
        if (OperatingSystem.IsWindows()) Ask();
        else Parse();
    }

    /// <summary>Gets how many pieces of memory there are.</summary>
    public int Count => _starts.Length;

    /// <summary>Determines whether a name is that of a file. The file need not be on disk.</summary>
    public static bool IsFile(string name)
    {
        return OperatingSystem.IsWindows() ? name.Length > 0 : name.StartsWith('/');
    }

    /// <summary>Determines whether a name is that of an ordinary file on disk.</summary>
    public static bool IsOnDisk(string name)
    {
        var made = OperatingSystem.IsWindows() ? Unlisted : Made;

        return IsFile(name) && !name.StartsWith(made, StringComparison.Ordinal);
    }

    /// <summary>Determines whether a file lies in a folder. The folder path must end with a separator.</summary>
    public static bool IsIn(string name, string folder)
    {
        return name.StartsWith(
            folder, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
    }

    /// <summary>Returns the first address of a piece.</summary>
    public long StartOf(int piece)
    {
        return _starts[piece];
    }

    /// <summary>Returns the first address past a piece.</summary>
    public long EndOf(int piece)
    {
        return _ends[piece];
    }

    /// <summary>
    ///     Returns where a piece starts in its file. On Windows this is its distance from the start of its library.
    /// </summary>
    public long OffsetOf(int piece)
    {
        return _offsets[piece];
    }

    /// <summary>Returns the name of a piece. The name is empty if the piece has none.</summary>
    public string NameOf(int piece)
    {
        return _names[piece];
    }

    /// <summary>
    ///     Determines whether a piece has a right. The letters <c>r</c>, <c>w</c> and <c>x</c> stand for reading,
    ///     writing and running.
    /// </summary>
    public bool Allows(int piece, char right)
    {
        return _rights[piece].IndexOf(right) >= 0;
    }

    /// <summary>Returns the piece that contains an address or a negative number if none does.</summary>
    public int Find(long address)
    {
        var first = 0;
        var last = _starts.Length - 1;
        while (first <= last)
        {
            var middle = (first + last) / 2;
            if (address < _starts[middle]) last = middle - 1;
            else if (address >= _ends[middle]) first = middle + 1;
            else return middle;
        }

        return -1;
    }

    /// <summary>Returns the name of the memory at an address. It is empty if there is none.</summary>
    public string NameAtAddress(long address)
    {
        var piece = Find(address);

        return piece < 0 ? string.Empty : _names[piece];
    }
}
