using System.Buffers.Binary;
using System.Reflection;
using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Compile.Shaping.Engine;
using CyutieVM.Core.Front.Cil.Extensions;
using AssemblyExtensions = System.Reflection.Metadata.AssemblyExtensions;

namespace CyutieVM.Core.Generate.Emit.Keys;

/// <summary>Represents the ways an engine finds its image from an address the runtime gives out.</summary>
internal sealed class ImageAnchors
{
    private const string Purpose = "image-anchor";

    private readonly IlTarget _target;
    private readonly KeySchedule _keys;
    private readonly ResourceReadings _resources;
    private readonly PointerReadings? _pointers;
    private readonly List<(AnchorSite Site, LiveTable Table, FieldDefinition Distance)> _used = [];
    private readonly Queue<int> _next = new();

    /// <summary>
    ///     Initializes the ways of one engine. The private ways are <c>null</c> when the build is not tied to a
    ///     release.
    /// </summary>
    public ImageAnchors(IlTarget target, KeySchedule keys, ResourceReadings resources, PointerReadings? pointers)
    {
        _target = target;
        _keys = keys;
        _resources = resources;
        _pointers = pointers;
    }

    public int Count => _used.Count;

    private ModuleDefinition Module =>
        _target.Holder.DeclaringModule ?? throw new EmissionException("This engine's holder belongs to no module.");

    /// <summary>Chooses a way for one routine. Every way is used before any is used again.</summary>
    public (AnchorSite Site, FieldDefinition Distance) Add(
        IReadOnlyList<MethodDefinition> methods, LiveTable table, Random draw)
    {
        PointerRoute[] routes = [.. (_pointers is null ? [] : PointerRoutes.All).Where(route => route.InMetadata)];
        if (_next.Count == 0)
        {
            var order = Enumerable.Range(0, routes.Length + 2).ToArray();
            draw.Shuffle(order);
            foreach (var way in order) _next.Enqueue(way);
        }

        var taken = _next.Dequeue();
        var site = taken switch
        {
            0 => Create(LocateMetadata, parts => parts.MetadataRva),
            1 => Create(LocateResource, parts => parts.DataRva(_resources.Resource!)),
            _ => Create(routes[taken - 2], methods)
        };
        var distance = ReadingFields.Record(_target);
        _used.Add((site, table, distance));

        return (site, distance);
    }

    /// <summary>Writes the distance of every routine for the built image after its live tables are filled.</summary>
    public void Fill(ImageParts parts)
    {
        foreach (var (site, table, distance) in _used)
            BinaryPrimitives.WriteInt64LittleEndian(parts.Data(distance), (long)table.PartRva - site.Rva(parts));
    }

    private AnchorSite Create(PointerRoute route, IReadOnlyList<MethodDefinition> methods)
    {
        var pointer = _pointers!.Add(route, methods);

        return Create(
            (edit, number) =>
            {
                List<CilInstruction> il = [];
                var code = new PointerCode(pointer, edit, il);
                route.Locate(code);
                il.Add(new CilInstruction(CilOpCodes.Ldloc, code.Start));
                il.Add(new CilInstruction(CilOpCodes.Stloc, number));

                return il;
            },
            parts => parts.RvaOf(route.Bytes(parts, pointer)));
    }

    private AnchorSite Create(
        Func<BodyEdit, CilLocalVariable, List<CilInstruction>> locate, Func<ImageParts, uint> rva)
    {
        return new AnchorSite
        {
            Known = ReadingFields.Known(_target),
            Drawn = new ReadingForm(_keys.Subkey($"{Purpose}/{_used.Count}/v1", ReadingForm.DrawnBytes)),
            Locate = locate,
            Rva = rva
        };
    }

    private List<CilInstruction> LocateMetadata(BodyEdit edit, CilLocalVariable number)
    {
        var corlib = Module.CorLibTypeFactory;
        var blob = edit.Body.Declare(new CilLocalVariable(corlib.Byte.MakePointerType()));
        var size = edit.Body.Declare(new CilLocalVariable(corlib.Int32));

        return
        [
            .. LoadAssembly(),
            new CilInstruction(CilOpCodes.Ldloca, blob),
            new CilInstruction(CilOpCodes.Ldloca, size),
            new CilInstruction(CilOpCodes.Call, Module.DefaultImporter.ImportMethod(
                typeof(AssemblyExtensions).GetMethod(nameof(AssemblyExtensions.TryGetRawMetadata))!)),
            new CilInstruction(CilOpCodes.Pop),
            new CilInstruction(CilOpCodes.Ldloc, blob),
            new CilInstruction(CilOpCodes.Conv_U8),
            new CilInstruction(CilOpCodes.Stloc, number)
        ];
    }

    private List<CilInstruction> LocateResource(BodyEdit edit, CilLocalVariable number)
    {
        var importer = Module.DefaultImporter;

        return
        [
            .. LoadAssembly(),
            new CilInstruction(CilOpCodes.Ldstr, _resources.Name),
            new CilInstruction(CilOpCodes.Callvirt, importer.ImportMethod(
                typeof(Assembly).GetMethod(nameof(Assembly.GetManifestResourceStream), [typeof(string)])!)),
            new CilInstruction(CilOpCodes.Castclass, importer.ImportType(typeof(UnmanagedMemoryStream))),
            new CilInstruction(CilOpCodes.Callvirt, importer.ImportMethod(typeof(UnmanagedMemoryStream)
                .GetProperty(nameof(UnmanagedMemoryStream.PositionPointer))!.GetMethod!)),
            new CilInstruction(CilOpCodes.Conv_U8),
            new CilInstruction(CilOpCodes.Stloc, number)
        ];
    }

    private IEnumerable<CilInstruction> LoadAssembly()
    {
        var importer = Module.DefaultImporter;

        return
        [
            new CilInstruction(CilOpCodes.Ldtoken, _target.Holder),
            new CilInstruction(CilOpCodes.Call, importer.ImportMethod(
                typeof(Type).GetMethod(nameof(Type.GetTypeFromHandle))!)),
            new CilInstruction(CilOpCodes.Callvirt, importer.ImportMethod(
                typeof(Type).GetProperty(nameof(Type.Assembly))!.GetMethod!))
        ];
    }
}
