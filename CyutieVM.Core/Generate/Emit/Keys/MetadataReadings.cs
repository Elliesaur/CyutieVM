using System.Buffers.Binary;
using AsmResolver.DotNet;

namespace CyutieVM.Core.Generate.Emit.Keys;

/// <summary>Represents the readings an engine makes of its metadata.</summary>
internal sealed class MetadataReadings
{
    private const string Purpose = "metadata-site";

    private const int Weights = 3;

    private const int DrawnBytes = SliceHash.KeyBytes + 6 * sizeof(ulong);

    private readonly IlTarget _target;
    private readonly KeySchedule _keys;
    private readonly List<MetadataSite> _sites = [];

    public MetadataReadings(IlTarget target, KeySchedule keys)
    {
        _target = target;
        _keys = keys;
    }

    public IReadOnlyList<MetadataSite> Sites => _sites;

    public MetadataSite Add()
    {
        var drawn = _keys.Subkey($"{Purpose}/{_sites.Count}/v1", DrawnBytes);
        var rest = drawn.AsSpan(SliceHash.KeyBytes);
        var module = _target.Holder.DeclaringModule
                     ?? throw new EmissionException("This engine's holder belongs to no module.");

        var record = DataRecord.Declare(_target, MetadataSite.RecordBytes);
        var known = new FieldDefinition(_target.NextName(), EngineAccess.Field, module.CorLibTypeFactory.Int64);
        _target.Holder.Fields.Add(known);

        var site = new MetadataSite
        {
            Record = record,
            Known = known,
            Hash = new SliceHash(drawn),
            Number = BinaryPrimitives.ReadUInt64LittleEndian(rest[16..]),
            Without = BinaryPrimitives.ReadUInt64LittleEndian(rest[24..]),
            Order = BinaryPrimitives.ReadUInt64LittleEndian(rest[32..]),
            Weight = 1 + rest[40] % Weights
        };
        _sites.Add(site);

        return site;
    }

    /// <summary>Writes the record of every site for the metadata the build wrote.</summary>
    public void Fill(ReadOnlySpan<byte> metadata, Func<FieldDefinition, byte[]> data)
    {
        if (_sites.Count == 0) return;

        var weights = _sites.Select(site => site.Weight).ToArray();
        var order = Enumerable.Range(0, _sites.Count).OrderBy(at => _sites[at].Order).ToArray();
        var laid = SliceCoverage.Lay(metadata.Length, weights, order);
        for (var at = 0; at < _sites.Count; at++)
        {
            var (start, length) = laid[at];
            _sites[at].Fill(data(_sites[at].Record), metadata.Slice(start, length), start);
        }
    }
}
