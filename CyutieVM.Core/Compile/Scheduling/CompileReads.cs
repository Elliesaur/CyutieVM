using AsmResolver.DotNet;

namespace CyutieVM.Core.Compile.Scheduling;

/// <summary>What one method's compile read of its pass besides the numberings.</summary>
internal sealed class CompileReads
{
    private readonly List<(Func<PassSources, string> Again, string Result)> _reads = [];
    private PassSources? _sources;

    public CompileReads(PassSources sources)
    {
        _sources = sources;
    }

    public PassSources Sources => _sources
                                  ?? throw new InvalidOperationException(
                                      "A closed record can no longer be queried for the pass it was made in.");

    public int Count => _reads.Count;

    public T Read<T>(Func<PassSources, T> read, Func<T, string> written)
    {
        var result = read(Sources);
        _reads.Add((sources => written(read(sources)), written(result)));

        return result;
    }

    public int Read(Func<PassSources, int> read)
    {
        return Read(read, static result => result.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    public int? Read(Func<PassSources, int?> read)
    {
        return Read(
            read, static result => result?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "none");
    }

    public bool Read(Func<PassSources, bool> read)
    {
        return Read(read, static result => result ? "yes" : "no");
    }

    public MethodDefinition? ReadMethod(Func<PassSources, MethodDefinition?> read)
    {
        var result = read(Sources);
        _reads.Add((sources => sources.NameOf(read(sources)), Sources.NameOf(result)));

        return result;
    }

    public void Close()
    {
        _sources = null;
    }

    public bool Matches(PassSources sources)
    {
        foreach (var (again, result) in _reads)
        {
            string now;
            try
            {
                now = again(sources);
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                return false;
            }

            if (!string.Equals(now, result, StringComparison.Ordinal)) return false;
        }

        return true;
    }
}
