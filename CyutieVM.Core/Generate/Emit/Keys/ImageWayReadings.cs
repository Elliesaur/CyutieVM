using System.Buffers.Binary;
using AsmResolver.DotNet;

namespace CyutieVM.Core.Generate.Emit.Keys;

/// <summary>Represents the readings an engine makes of its assembly through the image and the file.</summary>
internal sealed class ImageWayReadings
{
    private const string Purpose = "image-way";

    /// <summary>The newest release whose records the pointer ways are written for.</summary>
    private const int NewestKnown = 11;

    /// <summary>
    ///     Where the record of a module says where its image lies. What is in front of that has another size on
    ///     Windows.
    /// </summary>
    private const int LinuxSlot = 224;
    private const int WindowsSlot = 200;

    private const int LeastBytes = 1 << 16;

    private const int MostBytes = 1 << 18;

    private readonly IlTarget _target;
    private readonly KeySchedule _keys;
    private readonly IReadOnlyDictionary<ImageWay, MethodDefinition> _reads;
    private readonly CallForms _calls;
    private readonly BoundSystem _system;
    private readonly int _release;
    private readonly List<ImageWaySite> _sites = [];
    private FieldDefinition? _identity;

    public ImageWayReadings(
        IlTarget target, KeySchedule keys, IReadOnlyDictionary<ImageWay, MethodDefinition> reads,
        CallForms calls, BoundSystem system, int release)
    {
        _target = target;
        _keys = keys;
        _reads = reads;
        _calls = calls;
        _system = system;
        _release = release;
    }

    public IReadOnlyList<ImageWaySite> Sites => _sites;

    private ModuleDefinition Module =>
        _target.Holder.DeclaringModule ?? throw new EmissionException("This engine's holder belongs to no module.");

    /// <summary>Gets the ways this build can read in.</summary>
    public IEnumerable<ImageWay> Known => _reads.Keys.Order().Where(Fits);

    public ImageWaySite Add(ImageWay way)
    {
        var drawn = _keys.Subkey($"{Purpose}/{_sites.Count}/v1", FactSite.DrawnBytes);
        var site = new ImageWaySite(ReadingFields.Known(_target), drawn)
        {
            Way = way,
            Reads = _calls.Copy(_reads[way], FactSite.FormOf(drawn)),
            Offset = ReadingFields.Record(_target),
            Count = ReadingFields.Record(_target),
            Identity = _identity ??= ReadingFields.Record(_target),
            Record = ReadingFields.Record(_target),
            Bundled = way is ImageWay.BundleProbe ? ReadingFields.Record(_target) : null,
            Slot = _system is BoundSystem.Windows ? WindowsSlot : LinuxSlot
        };
        _sites.Add(site);

        return site;
    }

    /// <summary>Writes the records of every site for the image the build wrote.</summary>
    public void Fill(
        ReadOnlySpan<byte> range, long offset, long identity, ReadOnlySpan<byte> name,
        Func<FieldDefinition, (uint Rva, byte[] Data)> data)
    {
        if (_identity is null) return;

        BinaryPrimitives.WriteInt64LittleEndian(data(_identity).Data, identity);
        var seed = _keys.Subkey($"{Purpose}-parts/v1", sizeof(int));
        var draw = new Random(BinaryPrimitives.ReadInt32LittleEndian(seed));
        foreach (var site in _sites)
        {
            // A part is enough for each because the reading of the whole image and the slices cover every byte.
            var length = Math.Min(range.Length, draw.Next(LeastBytes, MostBytes));
            var start = draw.Next(range.Length - length + 1);
            var part = range.Slice(start, length);
            BinaryPrimitives.WriteInt64LittleEndian(data(site.Offset).Data, offset + start);
            BinaryPrimitives.WriteInt64LittleEndian(data(site.Count).Data, length);
            BinaryPrimitives.WriteUInt64LittleEndian(
                data(site.Record).Data, site.Correct(part, data(site.Offset).Rva, name));
            if (site.Bundled is { } bundled)
                BinaryPrimitives.WriteUInt64LittleEndian(data(bundled).Data, site.Expected(part));
        }
    }

    // The host lists the assemblies of the program it starts but not those the program loads itself. Windows has no
    // list of the files a process holds open.
    private bool Fits(ImageWay way)
    {
        return way switch
        {
            ImageWay.FieldRecord or ImageWay.Descriptor or ImageWay.ModulePointer or ImageWay.AssemblyPointer =>
                _release <= NewestKnown,
            ImageWay.ListedAssemblies => Module.ManagedEntryPoint is not null,
            ImageWay.OpenFiles => _system is BoundSystem.Linux,
            _ => true
        };
    }
}
