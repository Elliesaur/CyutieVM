using System.Buffers.Binary;
using AsmResolver;
using AsmResolver.DotNet;
using AsmResolver.PE.DotNet.Metadata.Tables;

namespace CyutieVM.Core.Generate.Emit.Keys;

/// <summary>Reads the image from where an embedded resource lies and builds that resource.</summary>
internal sealed class ResourceReadings
{
    private const string Purpose = "resource-site";

    private const int Weights = 3;

    private const int DrawnBytes = SliceHash.KeyBytes + 8 * sizeof(ulong);

    private readonly IlTarget _target;
    private readonly KeySchedule _keys;
    private readonly List<ResourceSite> _sites = [];
    private FieldDefinition? _floor;
    private ManifestResource? _resource;
    private string? _name;

    public ResourceReadings(IlTarget target, KeySchedule keys)
    {
        _target = target;
        _keys = keys;
    }

    public IReadOnlyList<ResourceSite> Sites => _sites;

    /// <summary>Gets the field whose data every reading stays above.</summary>
    public FieldDefinition? Floor => _floor;

    /// <summary>Gets the name of the resource. Reading it causes the resource to be embedded.</summary>
    public string Name => _name ??= _target.NextName();

    public ManifestResource? Resource => _resource;

    private int Lead => _keys.Subkey($"{Purpose}-lead/v1", 1)[0] & ~7;

    public ResourceSite Add()
    {
        var drawn = _keys.Subkey($"{Purpose}/{_sites.Count}/v1", DrawnBytes);
        var rest = drawn.AsSpan(SliceHash.KeyBytes);
        var module = _target.Holder.DeclaringModule
                     ?? throw new EmissionException("This engine's holder belongs to no module.");

        _floor ??= DataRecord.Declare(_target, sizeof(ulong));
        var known = new FieldDefinition(_target.NextName(), EngineAccess.Field, module.CorLibTypeFactory.Int64);
        _target.Holder.Fields.Add(known);

        var site = new ResourceSite
        {
            Resource = Name,
            Record = Lead + _sites.Count * ResourceSite.RecordBytes,
            Floor = _floor,
            Known = known,
            Hash = new SliceHash(drawn),
            Number = BinaryPrimitives.ReadUInt64LittleEndian(rest[16..]),
            Without = BinaryPrimitives.ReadUInt64LittleEndian(rest[24..]),
            DistanceKey = BinaryPrimitives.ReadUInt64LittleEndian(rest[32..]),
            LengthKey = BinaryPrimitives.ReadUInt64LittleEndian(rest[40..]),
            Order = BinaryPrimitives.ReadUInt64LittleEndian(rest[48..]),
            Weight = 1 + rest[56] % Weights
        };
        _sites.Add(site);

        return site;
    }

    /// <summary>Adds the resource to the module. Call this before its image is built.</summary>
    public void Embed(ModuleDefinition module)
    {
        if (_name is null || _resource is not null) return;

        var tail = _keys.Subkey($"{Purpose}-tail/v1", 1)[0] + 1;
        var content = new byte[Lead + _sites.Count * ResourceSite.RecordBytes + tail];
        var seed = _keys.Subkey($"{Purpose}-filler/v1", sizeof(int));
        new Random(BinaryPrimitives.ReadInt32LittleEndian(seed)).NextBytes(content);

        _resource = new ManifestResource(_name, ManifestResourceAttributes.Public, new DataSegment(content));
        module.Resources.Add(_resource);
    }

    public void Fill(Span<byte> resource, uint resourceRva, ReadOnlySpan<byte> bodies, uint bodiesRva)
    {
        var weights = _sites.Select(site => site.Weight).ToArray();
        var order = Enumerable.Range(0, _sites.Count).OrderBy(at => _sites[at].Order).ToArray();
        var laid = SliceCoverage.Lay(bodies.Length, weights, order);
        for (var at = 0; at < _sites.Count; at++)
        {
            var (start, length) = laid[at];
            _sites[at].Fill(resource, resourceRva, bodies.Slice(start, length), bodiesRva + (uint)start);
        }
    }
}
