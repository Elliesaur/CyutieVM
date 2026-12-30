namespace CyutieVM.Core.Vm;

public sealed partial class ProcessMaps
{
    /// <summary>The name prefix the kernel gives a memory file.</summary>
    private const string Made = "/memfd:";

    private const string Listing = "/proc/self/maps";

    private const string Gone = " (deleted)";

    private const int NameAt = 5;

    /// <summary>
    ///     Returns the name of the memory at an address. Unnamed memory takes the name of the piece right before it
    ///     because library data that is not in the file has no name.
    /// </summary>
    public string OwnerOf(long address)
    {
        var piece = Find(address);
        while (piece > 0 && _names[piece].Length == 0 && _ends[piece - 1] == _starts[piece]) piece--;

        return piece < 0 ? string.Empty : _names[piece];
    }

    /// <summary>Returns the first piece of a file with a path that has the given ending or a negative number.</summary>
    public int FindFile(string end)
    {
        for (var piece = 0; piece < _names.Length; piece++)
            if (_names[piece].EndsWith(end, StringComparison.Ordinal)
                || _names[piece].EndsWith(end + Gone, StringComparison.Ordinal))
                return piece;

        return -1;
    }

    /// <summary>Determines whether the file behind a piece has been deleted.</summary>
    public bool IsGone(int piece)
    {
        return _names[piece].EndsWith(Gone, StringComparison.Ordinal);
    }

    private void Parse()
    {
        var lines = KernelFiles.ReadText(Listing).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        _starts = new long[lines.Length];
        _ends = new long[lines.Length];
        _offsets = new long[lines.Length];
        _rights = new string[lines.Length];
        _names = new string[lines.Length];
        for (var at = 0; at < lines.Length; at++)
        {
            // A line has five parts and a sixth if the memory has a name.
            var parts = lines[at].Split(' ', NameAt + 1, StringSplitOptions.RemoveEmptyEntries);
            var range = parts[0].Split('-');
            _starts[at] = Convert.ToInt64(range[0], 16);
            _ends[at] = Convert.ToInt64(range[1], 16);
            _rights[at] = parts[1];
            _offsets[at] = Convert.ToInt64(parts[2], 16);
            _names[at] = parts.Length > NameAt ? parts[NameAt].Trim() : string.Empty;
        }
    }
}
