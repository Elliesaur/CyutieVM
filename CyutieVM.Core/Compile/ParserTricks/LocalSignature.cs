using AsmResolver.PE.DotNet.Metadata.Tables;

namespace CyutieVM.Core.Compile.ParserTricks;

/// <summary>A signature of local variables taken apart into the types it lists.</summary>
internal sealed class LocalSignature
{
    private const byte Kind = 0x07;

    private readonly byte[] _content;
    private readonly int _start;

    private LocalSignature(byte[] content, int start, IReadOnlyList<byte[]> types)
    {
        _content = content;
        _start = start;
        Types = types;
    }

    public IReadOnlyList<byte[]> Types { get; }

    /// <summary>
    ///     Reads a locals signature. Returns <c>null</c> for any other signature and for one with a function pointer or
    ///     an array with bounds.
    /// </summary>
    public static LocalSignature? Read(byte[] content)
    {
        if (content is not [Kind, _, ..]) return null;

        var start = 1;
        var count = ImageEditor.Decompress(content, ref start);
        List<byte[]> types = [];
        for (var at = start; types.Count < count;)
        {
            var from = at;
            if (!Skip(content, ref at)) return null;

            types.Add(content[from..at]);
        }

        return new LocalSignature(content, start, types);
    }

    public byte[] Replace(IEnumerable<byte[]> types)
    {
        return [.. _content[.._start], .. types.SelectMany(type => type)];
    }

    private static bool Skip(byte[] content, ref int at)
    {
        while (true)
            switch ((ElementType)content[at++])
            {
                case ElementType.Ptr or ElementType.ByRef or ElementType.SzArray or ElementType.Pinned:
                    continue;

                case ElementType.CModOpt or ElementType.CModReqD:
                    ImageEditor.Decompress(content, ref at);
                    continue;

                case ElementType.ValueType or ElementType.Class or ElementType.Var or ElementType.MVar:
                    ImageEditor.Decompress(content, ref at);
                    return true;

                case ElementType.GenericInst:
                    at++;
                    ImageEditor.Decompress(content, ref at);
                    for (var left = ImageEditor.Decompress(content, ref at); left > 0; left--)
                        if (!Skip(content, ref at))
                            return false;

                    return true;

                case ElementType.Array or ElementType.FnPtr:
                    return false;

                default:
                    return true;
            }
    }
}
