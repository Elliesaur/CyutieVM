using CyutieVM.Core.Crypto.Primitives;

namespace CyutieVM.Core.Select;

internal sealed class FormChooser
{
    private readonly SeededRandom _random;

    internal FormChooser(ulong seed, int shape)
    {
        _random = new SeededRandom(seed, (uint)shape);
    }

    internal int Of(int forms)
    {
        return _random.Next(forms);
    }

    internal ulong Word()
    {
        return _random.NextUInt64();
    }
}
