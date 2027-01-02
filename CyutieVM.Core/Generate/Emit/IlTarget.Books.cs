using AsmResolver.DotNet;
using CyutieVM.Core.Generate.Emit.Host;

namespace CyutieVM.Core.Generate.Emit;

// The routines that look up in a book what they call.
internal sealed partial class IlTarget
{
    private readonly List<(ApiMethod Routine, IReadOnlyList<(long Number, ApiMethod Runs)> Entries)> _books = [];

    public void UseBook(ApiMethod routine, IReadOnlyList<(long Number, ApiMethod Runs)> entries)
    {
        if (RunByClr) _books.Add((routine, entries));
    }

    /// <summary>
    ///     Replaces the comparisons of every routine that has a book. It has to follow every pass that changes what a
    ///     routine takes.
    /// </summary>
    public void WriteBooks(ulong seed)
    {
        if (_books.Count == 0) return;

        var books = new PhoneBooks(this, _supplied.GetValueOrDefault(RunWord.Named), seed);
        foreach (var (routine, entries) in _books)
            books.Write(Realises(routine), [.. entries.Select(entry => (entry.Number, Realises(entry.Runs)))]);

        books.AddOpening(Initialising().CilMethodBody!.Instructions);
    }
}
