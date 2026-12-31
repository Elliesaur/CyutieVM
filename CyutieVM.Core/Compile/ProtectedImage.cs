using System.Buffers.Binary;
using System.Text;
using AsmResolver.DotNet;
using AsmResolver.IO;
using AsmResolver.PE.DotNet.Metadata;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Compile.ParserTricks;
using CyutieVM.Core.Front.AntiDebug;
using CyutieVM.Core.Generate.Emit.Keys;

namespace CyutieVM.Core.Compile;

internal sealed class ProtectedImage
{
    private readonly BuiltImage _image;
    private readonly ImageReading? _reading;
    private readonly ImageEditor? _edited;

    private ProtectedImage(BuiltImage image, ImageReading? reading, ImageEditor? edited)
    {
        _image = image;
        _reading = reading;
        _edited = edited;
    }

    /// <summary>Gets where the part of the image that the readings cover ends.</summary>
    private uint CoveredEnd
    {
        get
        {
            if (_image.Directory.DotNetResources is not { } resources) return _image.MetadataEnd;

            // The engine's own resource is written last. The resources of the program come before it.
            return _reading?.Resources.Resource is { } own
                ? resources.Rva + FindRow(own).Offset
                : resources.Rva + resources.GetPhysicalSize();
        }
    }

    public static byte[] Create(
        ModuleDefinition module, FieldDefinition? table, ImageReading? reading, FieldDefinition? names,
        ParserTrickPlan? tricks)
    {
        reading?.Resources.Embed(module);
        if (reading?.Pointers is { Sites.Count: > 0 } exposed) exposed.Expose(module);

        // No pass moves a routine to another type after this.
        if (reading is not null) CodeReadings.Settle(module);
        var prepared = tricks?.Prepare(module, reading);
        var image = BuiltImage.Build(module);

        // The slots cover the heaps. The tricks have to change the heaps first.
        var edited = tricks?.Apply(
            image.Result.ConstructedImage!, prepared!, image.RowOf, reading?.Described ?? [],
            reading?.Attributed ?? []);
        image.LayOut();
        edited?.Finish(image);

        return new ProtectedImage(image, reading, edited).Fill(table, names);
    }

    private byte[] Fill(FieldDefinition? table, FieldDefinition? names)
    {
        if (names is not null) FillNames(names);
        if (_reading is not null) FillReadings(_reading);
        if (_reading?.Direct is { Sites.Count: > 0 } direct) FillImageWays(direct);

        // These come last because the table covers the data of every field and the fold covers the table.
        if (table is not null) AntiDebugTable.Write(_image.Result, _image.File, table, _reading?.Whole.Slots);
        if (_reading is not null) FillFold(_reading.Whole);

        using var written = new MemoryStream();
        _image.File.Write(written);
        var bytes = written.ToArray();

        // The records of the engine's resource go into the written file because nothing covers that resource.
        if (_reading?.Resources is { Sites.Count: > 0 } resources) FillResource(resources, bytes);

        return bytes;
    }

    private void FillReadings(ImageReading reading)
    {
        reading.Watches.Verify();

        // The slices cover the metadata. The metadata says where every field lies.
        var facts = new ImageFacts(_image.Result, _image.File);
        var overlaid = reading.Asked.Overlay(facts);
        if (reading.Slices is { Sites.Count: > 0 } slices) FillSlices(slices, overlaid);

        reading.Code.Fill(method => _image.CodeOf(method).Data, _image.DataOf);
        reading.Facts.Fill(
            member => _image.Result.TokenMapping[member].ToInt32(), _image.SignatureOf, _image.DataOf);
        reading.Asked.Fill(facts);
        reading.Offers.Fill(_edited?.Offers ?? [], facts, _image.DataOf);
        if (reading.Metadata.Sites.Count > 0)
            reading.Metadata.Fill(_image.Read(_image.Metadata.Rva, _image.MetadataEnd), _image.DataOf);
        if (reading.Live.Tables.Count > 0)
            reading.Live.Fill(
                _image.Read(_image.Bodies.Start, CoveredEnd), _image.Bodies.Start, _image.Place);

        reading.Anchors.Fill(new ImageParts(_image.Result));
        reading.Compiled.Fill(method => _image.CodeOf(method).Data.Length, _image.DataOf);
        reading.Heard?.Fill(method => _image.CodeOf(method).Data.Length, _image.DataOf);
        reading.Positions.Fill(_image.DataOf);
        reading.Pointers?.Fill(new ImageParts(_image.Result));
    }

    private void FillSlices(ImageSlices slices, IReadOnlySet<uint> overlaid)
    {
        var (start, bodies) = _image.Bodies;
        var end = CoveredEnd;
        if (bodies == 0 || bodies > _image.Metadata.Rva)
            throw new InvalidOperationException("The metadata of the image does not follow the method bodies.");

        // Slots filled after this are all field data. A span without field data is final already. Field data lies
        // inside one only where the build lays a field over the code and nothing writes to such a field.
        if (_image.ListFieldData().Any(
                data => data.Start < end && data.End > start && !overlaid.Contains(data.Start)))
            throw new InvalidOperationException(
                "Field data lies among the method bodies or the metadata that a slice reads.");

        slices.Fill(_image.Read(start, end), start, _image.Place);
    }

    private void FillImageWays(ImageWayReadings readings)
    {
        var start = _image.Bodies.Start;
        var end = CoveredEnd;
        var content = _image.Read(start, end);
        var section = _image.FindSection(start, end);
        var offset = (long)section.Offset + (start - section.Rva);

        var row = _image.Tables.GetTable<ModuleDefinitionRow>(TableIndex.Module)[0];
        var version = _image.Metadata.GetStream<GuidStream>().GetGuidByIndex(row.Mvid);
        var at = content.IndexOf(version.ToByteArray());
        if (at < 0) throw new InvalidOperationException("The module version id is missing from the image.");

        var name = Encoding.UTF8.GetBytes(_image.Metadata.GetStream<StringsStream>().GetStringByIndex(row.Name)!);
        readings.Fill(content, offset, offset + at, name, field =>
        {
            var placed = _image.Place(field);

            return placed.Rva < start || placed.Rva >= end
                ? placed
                : throw new InvalidOperationException("A record of an image reading lies in what the reading covers.");
        });
    }

    private void FillFold(ImageFold fold)
    {
        // The builder lays out the .NET header, the field data and the bodies ahead of the metadata.
        var placed = _image.Place(fold.Slots);
        var start = _image.Directory.Rva;
        if (start >= placed.Rva || placed.Rva >= _image.Metadata.Rva)
            throw new InvalidOperationException("The slots of the image fold do not lie inside the hashed image.");

        fold.Fill(placed.Data, _image.Read(start, CoveredEnd), (int)(placed.Rva - start), start);
    }

    private void FillResource(ResourceReadings readings, byte[] bytes)
    {
        var (start, end) = _image.Bodies;
        var resource = readings.Resource!;
        var rva = _image.Directory.DotNetResources!.Rva + FindRow(resource).Offset + sizeof(int);
        var length = resource.EmbeddedDataSegment!.GetPhysicalSize();

        // A reading takes its part from between the floor and the resource. That range must be one mapped run.
        var floor = _image.Place(readings.Floor!).Rva;
        if (floor >= start || end > rva)
            throw new InvalidOperationException(
                "The field data, the method bodies and the resources of the image are not in that order.");

        var section = _image.FindSection(floor, rva + length);
        var content = bytes.AsSpan((int)section.Offset);
        readings.Fill(
            content.Slice((int)(rva - section.Rva), (int)length), rva,
            content.Slice((int)(start - section.Rva), (int)(end - start)), start);
    }

    private ManifestResourceRow FindRow(ManifestResource resource)
    {
        return _image.Tables.GetTable<ManifestResourceRow>(TableIndex.ManifestResource)
            [(int)_image.RowOf(resource) - 1];
    }

    private void FillNames(FieldDefinition names)
    {
        var placed = _image.Place(names);
        var heap = _image.Metadata.GetStream<StringsStream>();
        using var held = new MemoryStream();
        heap.Write(new BinaryStreamWriter(held));
        var bytes = held.ToArray();

        // The slots store their distance to the heap. It is only constant inside one section.
        _image.FindSection(Math.Min(placed.Rva, heap.Rva), Math.Max(placed.Rva, heap.Rva) + 1);

        var folded = NameFold.Basis;
        foreach (var one in bytes) folded = unchecked((folded ^ one) * NameFold.Prime);

        BinaryPrimitives.WriteInt64LittleEndian(
            placed.Data.AsSpan(NameFold.DistanceAt), (long)heap.Rva - placed.Rva);
        BinaryPrimitives.WriteInt64LittleEndian(placed.Data.AsSpan(NameFold.LengthAt), bytes.Length);
        BinaryPrimitives.WriteInt64LittleEndian(
            placed.Data.AsSpan(NameFold.FoldAt), unchecked((long)folded));
    }
}
