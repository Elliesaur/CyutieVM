using CyutieVM.Core.Crypto.Primitives;

namespace CyutieVM.Core.Generate;

internal sealed class WordStream
{
    private readonly SeededRandom _random;

    public WordStream(ulong seed, ulong domain)
    {
        _random = new SeededRandom(seed, domain);
    }

    public ulong Next()
    {
        return _random.NextUInt64();
    }
}
