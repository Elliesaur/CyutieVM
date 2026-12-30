using System.Buffers.Binary;
using AsmResolver;
using AsmResolver.DotNet;
using AsmResolver.DotNet.Builder;
using AsmResolver.PE.DotNet.Metadata;
using AsmResolver.PE.DotNet.Metadata.Tables;
using AsmResolver.PE.File;

namespace CyutieVM.Core.Front.AntiDebug;

/// <summary>
///     Writes a module whose integrity table covers every method body and every run of initial data it contains.
/// </summary>
internal static class AntiDebugTable
{
    public static void Write(PEImageBuildResult built, PEFile file, FieldDefinition table, FieldDefinition? later)
    {
        var image = built.ConstructedImage
            ?? throw new InvalidOperationException("The module could not be built into an image to write its integrity table.");

        var tables = image.DotNetDirectory!.Metadata!.GetStream<TablesStream>();
        var rvas = tables.GetTable<FieldRvaRow>(TableIndex.FieldRva);

        var ranges = 0;
        if (Data(rvas, built.TokenMapping[table].Rid) is { Segment: DataSegment anchor } placed
            && file.TryGetSectionContainingRva(placed.Rva, out var section))
        {
            List<(uint Start, uint End)> covered = [];
            covered.AddRange(Around(Span(Bodies(tables)), placed.Rva, anchor.Data.Length));
            var data = Around(Span(InitialData(rvas)), placed.Rva, anchor.Data.Length);
            if (later is not null && Data(rvas, built.TokenMapping[later].Rid) is { } unwritten)
                data = data.SelectMany(range => Around(range, unwritten.Rva, (int)unwritten.Segment.GetPhysicalSize()));

            covered.AddRange(data);
            covered.RemoveAll(range => range.End <= range.Start
                                       || !section.ContainsRva(range.Start)
                                       || !section.ContainsRva(range.End - 1));
            if (covered.Any(range => !ImageSpan.Contains(file, section, range.Start, range.End - range.Start)))
                throw new InvalidOperationException(
                    "A range of the integrity table lies outside the span the running image contains.");

            var slots = anchor.Data;
            var marker = BinaryPrimitives.ReadInt64LittleEndian(slots.AsSpan(AntiDebugInjection.MarkerAt));
            Array.Clear(slots);
            using var laid = new MemoryStream();
            file.Write(laid);
            var written = laid.GetBuffer();
            var folded = AntiDebugServices.Parts.Basis;
            if (16 + 16 * covered.Count > AntiDebugInjection.PlacedAt)
                throw new InvalidOperationException("The integrity table has no room for every range it covers.");

            for (var at = 0; at < covered.Count; at++)
            {
                var (start, end) = covered[at];
                var offset = start - section.Rva + section.Offset;
                folded = Hash(written.AsSpan((int)offset, (int)(end - start)), folded);
                BinaryPrimitives.WriteInt64LittleEndian(slots.AsSpan(16 + 16 * at), (long)start - placed.Rva);
                BinaryPrimitives.WriteInt64LittleEndian(slots.AsSpan(24 + 16 * at), end - start);
                ranges++;
            }

            BinaryPrimitives.WriteInt64LittleEndian(slots.AsSpan(0), ranges);
            BinaryPrimitives.WriteUInt64LittleEndian(slots.AsSpan(8), folded);
            BinaryPrimitives.WriteInt64LittleEndian(slots.AsSpan(AntiDebugInjection.PlacedAt), (long)(placed.Rva - section.Rva + section.Offset));
            BinaryPrimitives.WriteInt64LittleEndian(slots.AsSpan(AntiDebugInjection.MarkerAt), marker);
        }
    }

    private static ulong Hash(ReadOnlySpan<byte> bytes, ulong begun)
    {
        var hash = begun;
        foreach (var one in bytes) hash = unchecked((hash ^ one) * AntiDebugServices.Parts.Prime);

        return hash;
    }

    internal static IEnumerable<(uint Start, uint End)> Bodies(TablesStream tables)
    {
        foreach (var row in tables.GetTable<MethodDefinitionRow>(TableIndex.Method))
            if (row.Body is { IsBounded: true } body && body.GetSegment() is { } segment)
                yield return (body.Rva, body.Rva + segment.GetPhysicalSize());
    }

    internal static IEnumerable<(uint Start, uint End)> InitialData(MetadataTable<FieldRvaRow> rvas)
    {
        foreach (var row in rvas)
            if (row.Data is { IsBounded: true } reference && reference.GetSegment() is { } segment)
                yield return (reference.Rva, reference.Rva + segment.GetPhysicalSize());
    }

    internal static (uint Start, uint End) Span(IEnumerable<(uint Start, uint End)> ranges)
    {
        var start = uint.MaxValue;
        var end = 0U;
        foreach (var range in ranges)
        {
            start = Math.Min(start, range.Start);
            end = Math.Max(end, range.End);
        }

        return start < end ? (start, end) : (0, 0);
    }

    private static IEnumerable<(uint Start, uint End)> Around((uint Start, uint End) range, uint table, int length)
    {
        var after = table + (uint)length;
        if (after <= range.Start || table >= range.End)
        {
            yield return range;
            yield break;
        }

        yield return (range.Start, Math.Min(range.End, table));
        yield return (Math.Max(range.Start, after), range.End);
    }

    /// <summary>
    ///     Returns the initial data of the field with the given row number and its location in the image.
    /// </summary>
    internal static (uint Rva, ISegment Segment)? Data(MetadataTable<FieldRvaRow> rvas, uint field)
    {
        foreach (var row in rvas)
            if (row.Field == field && row.Data is { IsBounded: true } reference && reference.GetSegment() is { } segment)
                return (reference.Rva, segment);

        return null;
    }
}
