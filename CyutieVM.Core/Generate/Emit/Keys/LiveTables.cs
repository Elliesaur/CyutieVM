using AsmResolver.DotNet;

namespace CyutieVM.Core.Generate.Emit.Keys;

/// <summary>Represents the tables an engine hides its live values with.</summary>
internal sealed class LiveTables
{
    private const string Purpose = "live-table";

    private const int Most = 8;

    private readonly IlTarget _target;
    private readonly KeySchedule _keys;
    private readonly List<LiveTable> _tables = [];

    public LiveTables(IlTarget target, KeySchedule keys)
    {
        _target = target;
        _keys = keys;
    }

    public IReadOnlyList<LiveTable> Tables => _tables;

    /// <summary>Returns a random table and declares it if it is new.</summary>
    public LiveTable Take(Random draw)
    {
        var at = draw.Next(Most);
        if (at < _tables.Count) return _tables[at];

        var table = new LiveTable(_target, _keys.Subkey($"{Purpose}/{_tables.Count}/v1", LiveTable.DrawnBytes));
        _tables.Add(table);

        return table;
    }

    /// <summary>Fills every table for the image the build wrote.</summary>
    public void Fill(ReadOnlySpan<byte> range, uint rangeRva, Func<FieldDefinition, (uint Rva, byte[] Data)> data)
    {
        foreach (var table in _tables)
        {
            var (rva, held) = data(table.Field);
            table.Fill(held, rva, range, rangeRva);
        }
    }
}
