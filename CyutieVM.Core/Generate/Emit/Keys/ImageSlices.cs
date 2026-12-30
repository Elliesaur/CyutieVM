using System.Buffers.Binary;
using AsmResolver.DotNet;

namespace CyutieVM.Core.Generate.Emit.Keys;

/// <summary>Represents the readings of the image that the routines of one engine make for themselves.</summary>
internal sealed class ImageSlices
{
    private const string Purpose = "image-slice";

    private const int FewestTables = 4;

    private const int MostTables = 8;

    private const int Weights = 3;

    /// <summary>One site in this many also depends on the reading of the whole image.</summary>
    private const int WholeOneIn = 4;

    private const int DrawnBytes = SliceHash.KeyBytes + 49;

    private readonly IlTarget _target;
    private readonly KeySchedule _keys;
    private readonly ImageFold _whole;
    private readonly SliceTable?[] _tables;
    private readonly List<SliceSite> _sites = [];
    private readonly HashSet<ulong> _numbers = [0];
    private int _drawn;

    public ImageSlices(IlTarget target, KeySchedule keys, ImageFold whole)
    {
        _target = target;
        _keys = keys;
        _whole = whole;

        var tables = keys.Subkey($"{Purpose}-tables/v1", 1)[0];
        _tables = new SliceTable?[FewestTables + tables % (MostTables - FewestTables + 1)];
    }

    public IReadOnlyList<SliceSite> Sites => _sites;

    public IEnumerable<SliceTable> Tables => _tables.OfType<SliceTable>();

    /// <summary>Determines whether a method is part of a reading. Such a method must not make one of its own.</summary>
    public bool Reads(MethodDefinition method)
    {
        return ReferenceEquals(method, _whole.Read) || ReferenceEquals(method, _whole.Limit);
    }

    public SliceSite Add()
    {
        var drawn = _keys.Subkey($"{Purpose}/{_drawn++}/v1", DrawnBytes);
        var rest = drawn.AsSpan(SliceHash.KeyBytes);

        var number = BinaryPrimitives.ReadUInt64LittleEndian(rest);
        while (!_numbers.Add(number)) number++;

        var at = rest[24] % _tables.Length;
        var table = _tables[at] ??= SliceTable.Declare(_target);

        var module = _target.Holder.DeclaringModule
                     ?? throw new EmissionException("This engine's holder belongs to no module.");
        var known = new FieldDefinition(_target.NextName(), EngineAccess.Field, module.CorLibTypeFactory.UInt64);
        _target.Holder.Fields.Add(known);

        var site = new SliceSite
        {
            Table = table,
            Record = table.Take(),
            Hash = new SliceHash(drawn),
            Known = known,
            Number = number,
            Offset = BinaryPrimitives.ReadUInt16LittleEndian(rest[16..]),
            Order = BinaryPrimitives.ReadUInt64LittleEndian(rest[18..]),
            Weight = 1 + rest[26] % Weights,
            Limit = _whole.Limit,
            Whole = _drawn % WholeOneIn == 1 ? _whole : null,
            Given = BinaryPrimitives.ReadUInt64LittleEndian(rest[27..]),
            BySpan = (rest[43] & 1) != 0
        };
        _sites.Add(site);

        return site;
    }

    /// <summary>Gives every table its size. Call it after the last site is chosen.</summary>
    public void Close()
    {
        foreach (var table in Tables) table.Close();
    }

    /// <summary>Writes the records of every site for the image the build wrote.</summary>
    public void Fill(
        ReadOnlySpan<byte> content, uint contentRva, Func<FieldDefinition, (uint Rva, byte[] Data)> data)
    {
        var weights = new int[_sites.Count];
        var order = new int[_sites.Count];
        for (var at = 0; at < _sites.Count; at++)
        {
            weights[at] = _sites[at].Weight;
            order[at] = at;
        }

        Array.Sort(order, (one, other) => _sites[one].Order.CompareTo(_sites[other].Order));
        var laid = SliceCoverage.Lay(content.Length, weights, order);

        Dictionary<SliceTable, (uint Rva, byte[] Data)> found = [];
        foreach (var table in Tables) found[table] = data(table.Field);

        for (var at = 0; at < _sites.Count; at++)
        {
            var (start, length) = laid[at];
            var (rva, held) = found[_sites[at].Table];
            _sites[at].Fill(held, rva, content.Slice(start, length), contentRva + (uint)start);
        }
    }
}
