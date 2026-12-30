using CyutieVM.Core.Select.Sets;
using CyutieVM.Core.Values;

namespace CyutieVM.Core.Protection.Encoding;

/// <summary>Encodes constants under a key and decodes them inline in the compiled program.</summary>
internal interface IEncoding
{
    string Name { get; }

    Value Encode(Value plain, ReadOnlySpan<byte> key);

    Term Decode(ReadOnlySpan<byte> key);
}
