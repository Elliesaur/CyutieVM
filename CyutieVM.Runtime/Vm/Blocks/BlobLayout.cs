using CyutieVM.Core.Vm.Dispatch;

namespace CyutieVM.Core.Vm.Blocks;

/// <summary>Provides the field order and byte order of one build's blobs.</summary>
public sealed class BlobLayout
{
    /// <summary>The number of header fields.</summary>
    public const int HeaderFieldCount = 3;

    private readonly int[] _headerOrder;

    private BlobLayout(int[] headerOrder, bool bigEndian, bool constantsBeforeRegions)
    {
        _headerOrder = headerOrder;
        BigEndian = bigEndian;
        ConstantsBeforeRegions = constantsBeforeRegions;
    }

    /// <summary>Gets whether an integer's bytes are written most significant first.</summary>
    public bool BigEndian { get; }

    /// <summary>Gets whether the constant pool is written before the region table.</summary>
    public bool ConstantsBeforeRegions { get; }

    /// <summary>Chooses the layout that one build writes and reads.</summary>
    /// <param name="buildSeed">The seed every diversified choice in this build derives from.</param>
    /// <returns>The layout.</returns>
    public static BlobLayout FromSeed(ulong buildSeed)
    {
        if (buildSeed == 0) return new BlobLayout([0, 1, 2], false, false);

        var state = KeyedDispatch.Advance(buildSeed, buildSeed);
        int[] order = [0, 1, 2];
        for (var i = HeaderFieldCount - 1; i > 0; i--)
        {
            state = KeyedDispatch.Advance(state, buildSeed);
            var j = (int)(state % (ulong)(i + 1));
            (order[i], order[j]) = (order[j], order[i]);
        }

        state = KeyedDispatch.Advance(state, buildSeed);
        var bigEndian = (state & 1) != 0;
        state = KeyedDispatch.Advance(state, buildSeed);

        return new BlobLayout(order, bigEndian, (state & 1) != 0);
    }

    /// <summary>Gets which header field is written in one position.</summary>
    /// <param name="position">The position counted from the start of the header.</param>
    /// <returns>The field's own index.</returns>
    public int HeaderFieldAt(int position)
    {
        return _headerOrder[position];
    }
}
