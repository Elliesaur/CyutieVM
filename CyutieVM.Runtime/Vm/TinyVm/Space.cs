namespace CyutieVM.Core.Vm.TinyVm;

// One address space through which a program's cells are read and written.
internal sealed class Space
{
    private readonly Func<long, long> _load;

    private readonly Action<long, long> _store;

    internal Space(Func<long, long> ld, Action<long, long> sr)
    {
        _load = ld;
        _store = sr;
    }

    internal long Load(long at)
    {
        return _load(at);
    }

    internal void Store(long at, long word)
    {
        _store(at, word);
    }
}
