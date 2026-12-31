using System.Buffers.Binary;
using AsmResolver;
using AsmResolver.PE.File;
using AsmResolver.PE.Win32Resources;

namespace CyutieVM.Core.Compile.ParserTricks.Loader;

/// <summary>
///     Adds Windows resources in three levels. All entries of a level lead to the same table below. A tool that lists
///     every resource finds half a billion of them. The runtime reads none.
/// </summary>
internal sealed class SharedResources : ImageTrick
{
    // Some tools skip a table with more than a thousand entries. The program's own come on top of these.
    private const int Entries = 800;

    private const int NamedCountAt = 12;
    private const int NumberedCountAt = 14;
    private const int TableHeader = 16;
    private const int EntrySize = 8;

    public override string Name => "shared-resources";

    public override ParserTrickLayer Layer => ParserTrickLayer.Loader;

    public override void Prepare(ModuleEditor module)
    {
        var root = module.Module.NativeResourceDirectory ??= new ResourceDirectory(0u);

        // Entries are sorted by number. These come after the ones of the program.
        var first = root.Entries.Select(entry => entry.Id).DefaultIfEmpty().Max() + 1;
        var types = AddTables(root, first);
        var names = AddTables(types, 1);
        for (var id = 1u; id <= Entries; id++) names.Entries.Add(new ResourceData(id, new DataSegment([0])));
    }

    public override void Apply(ImageEditor image)
    {
        image.AfterLayout(Share);
    }

    /// <summary>Adds empty tables to a table and returns the first of them.</summary>
    private static ResourceDirectory AddTables(ResourceDirectory table, uint first)
    {
        var added = Enumerable.Range(0, Entries).Select(at => new ResourceDirectory(first + (uint)at)).ToList();
        foreach (var one in added) table.Entries.Add(one);

        return added[0];
    }

    private static void Share(BuiltImage file)
    {
        var place = file.File.OptionalHeader.GetDataDirectory(DataDirectoryIndex.ResourceDirectory);
        var tree = file.Read(place.VirtualAddress, place.VirtualAddress + place.Size).ToArray();
        ShareTable(tree, ShareTable(tree, 0));
        file.Patch(place.VirtualAddress, tree);
    }

    /// <summary>Has every added entry of a table lead where the first one leads and returns that place.</summary>
    private static int ShareTable(Span<byte> tree, int table)
    {
        var count = BinaryPrimitives.ReadUInt16LittleEndian(tree[(table + NamedCountAt)..])
                    + BinaryPrimitives.ReadUInt16LittleEndian(tree[(table + NumberedCountAt)..]);
        var added = tree.Slice(table + TableHeader + (count - Entries) * EntrySize, Entries * EntrySize);
        var below = BinaryPrimitives.ReadUInt32LittleEndian(added[sizeof(uint)..]);
        for (var at = sizeof(uint); at < added.Length; at += EntrySize)
            BinaryPrimitives.WriteUInt32LittleEndian(added[at..], below);

        // The highest bit says that a table follows.
        return (int)(below & int.MaxValue);
    }
}
