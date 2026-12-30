using System.Reflection;
using System.Runtime.InteropServices;
using AsmResolver;
using AsmResolver.DotNet;
using AsmResolver.DotNet.Builder;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE;
using AsmResolver.PE.Builder;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Compile.ParserTricks;
using CyutieVM.Core.Compile.ParserTricks.Bodies;
using CyutieVM.Core.Compile.ParserTricks.Members;
using CyutieVM.Core.Compile.Shaping.Engine;
using CyutieVM.Core.Generate.Emit.Keys;
using Xunit;
using FieldAttributes = AsmResolver.PE.DotNet.Metadata.Tables.FieldAttributes;
using MethodAttributes = AsmResolver.PE.DotNet.Metadata.Tables.MethodAttributes;
using TypeAttributes = AsmResolver.PE.DotNet.Metadata.Tables.TypeAttributes;

namespace CyutieVM.Tests;

[Collection("Loaded assemblies")]
public sealed class ParserTrickTests
{
    private const ulong Seed = 0x1234;

    [Fact]
    public void EveryTrickLeavesTheTokensOfTheProgramAlone()
    {
        foreach (var trick in ParserTrickCatalog.Tricks.OfType<ImageTrick>())
        {
            var image = BuildImage();
            var before = ReadNames(image);

            var editor = new ImageEditor(image, Seed, []);
            trick.Apply(editor);
            editor.Save();

            Assert.Equal(before, ReadNames(image)[..before.Count]);
        }
    }

    [Fact]
    public void SortedTablesStaySortedUnderEveryTrickThatInserts()
    {
        foreach (var trick in ParserTrickCatalog.Tricks.OfType<ImageTrick>())
        {
            var image = BuildImage();
            var editor = new ImageEditor(image, Seed, []);
            trick.Apply(editor);

            Assert.True(IsSorted(editor.Rows<CustomAttributeRow>().Select(row => row.Parent)), trick.Name);
            Assert.True(IsSorted(editor.Rows<GenericParameterRow>().Select(row => row.Owner)), trick.Name);
            Assert.True(IsSorted(editor.Rows<GenericParameterConstraintRow>().Select(row => row.Owner)), trick.Name);
            Assert.True(IsSorted(editor.Rows<MethodSemanticsRow>().Select(row => row.Association)), trick.Name);
            Assert.True(IsSorted(editor.Rows<ImplementationMapRow>().Select(row => row.MemberForwarded)), trick.Name);
        }
    }

    [Fact]
    public void AllLeavesOutTheTricksThatStopReflection()
    {
        var names = ParserTrickCatalog.Parse(["all"]);

        Assert.Equal(ParserTrickCatalog.Tricks.Where(trick => trick.KeepsReflection).Select(trick => trick.Name), names);
        Assert.Throws<NotSupportedException>(() => ParserTrickCatalog.Parse(["no-such-trick"]));
    }

    [Fact]
    public void AWidenedBranchReachesWhatItDidBefore()
    {
        var code = new CilMethodBody().Instructions;
        var near = code.Add(CilOpCodes.Br_S, new CilInstructionLabel());
        var far = code.Add(CilOpCodes.Leave_S, new CilInstructionLabel());
        near.Operand = far.CreateLabel();
        for (var at = 0; at <= sbyte.MaxValue; at++) code.Add(CilOpCodes.Nop);
        far.Operand = code.Add(CilOpCodes.Ret).CreateLabel();

        JumpShape.Widen(code);

        Assert.Equal(CilCode.Br_S, near.OpCode.Code);
        Assert.Equal(CilCode.Leave, far.OpCode.Code);
    }

    [Fact]
    public void AStructThatStatesNoSizeHasTheSizeOfItsData()
    {
        const int most = 80;
        var module = new ModuleDefinition("Sizes", KnownCorLibs.SystemRuntime_v10_0_0_0);
        new AssemblyDefinition("Sizes", new Version(1, 0)).Modules.Add(module);
        var holder = new TypeDefinition(
            null, "Holder", TypeAttributes.Public, module.CorLibTypeFactory.Object.Type);
        module.TopLevelTypes.Add(holder);
        for (var size = 1; size <= most; size++) holder.Fields.Add(CreateData(module, size));

        var image = new ManagedPEImageBuilder().CreateImage(module).ConstructedImage!;
        var editor = new ImageEditor(image, Seed, []);
        new StructData().Apply(editor);
        editor.Save();
        using var file = new MemoryStream();
        new ManagedPEFileBuilder().CreateFile(image).Write(file);
        var loaded = Assembly.Load(file.ToArray()).GetType("Holder")!;

        for (var size = 1; size <= most; size++)
            Assert.Equal(size, Marshal.SizeOf(loaded.GetField($"Data{size}")!.FieldType));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(9)]
    [InlineData(40)]
    public void TheRuntimeFindsNoRowThatMakesADecoyTheOverride(int count)
    {
        var module = new ModuleDefinition("Overrides", KnownCorLibs.SystemRuntime_v10_0_0_0);
        var type = new TypeDefinition(RuntimeRenamer.Marker, "Routines", TypeAttributes.Class);
        module.TopLevelTypes.Add(type);
        for (var at = 0; at < count; at++) type.Methods.Add(CreateRoutine(module, $"Routine{at}"));

        var trick = new TwinOverrides();
        var none = new HashSet<MethodDefinition>();
        var prepared = new ModuleEditor(module, Seed, none, none);
        prepared.Start(trick.Name);
        trick.Prepare(prepared);
        var built = new ManagedPEImageBuilder().CreateImage(module);
        var editor = new ImageEditor(built.ConstructedImage!, Seed, [])
        {
            Notes = prepared.Notes.ToDictionary(
                note => note.Key,
                note => (IReadOnlySet<uint>)note.Value.Select(one => built.TokenMapping[one].Rid).ToHashSet())
        };
        editor.Start(trick.Name);
        trick.Apply(editor);

        var owners = editor.Rows<MethodImplementationRow>().Select(row => row.Class).ToArray();
        Assert.NotEmpty(owners);
        Assert.DoesNotContain(owners.Where(owner => owner != owners.Max()), owner => IsFound(owners, owner));
    }

    [Fact]
    public void TheImageHashDependsOnEveryByte()
    {
        var content = new byte[61];
        new Random(7).NextBytes(content);
        var hash = ImageFold.Hash(content, Seed);
        for (var at = 0; at < content.Length; at++)
        {
            content[at] ^= 1;
            Assert.NotEqual(hash, ImageFold.Hash(content, Seed));
            content[at] ^= 1;
        }
    }

    private static FieldDefinition CreateData(ModuleDefinition module, int size)
    {
        var layout = new TypeDefinition(
            null, $"Layout{size}", TypeAttributes.Public | TypeAttributes.Sealed | TypeAttributes.ExplicitLayout,
            module.DefaultImporter.ImportType(typeof(ValueType)))
        {
            ClassLayout = new ClassLayout(1, (uint)size)
        };
        module.TopLevelTypes.Add(layout);

        return new FieldDefinition(
            $"Data{size}", FieldAttributes.Public | FieldAttributes.Static, layout.ToTypeSignature())
        {
            FieldRva = new DataSegment(new byte[size]), HasFieldRva = true
        };
    }

    private static MethodDefinition CreateRoutine(ModuleDefinition module, string name)
    {
        var routine = new MethodDefinition(
            name, MethodAttributes.Assembly | MethodAttributes.Static,
            MethodSignature.CreateStatic(module.CorLibTypeFactory.Int64, [module.CorLibTypeFactory.Int64]));
        routine.CilMethodBody = new CilMethodBody();
        routine.CilMethodBody.Instructions.Add(CilOpCodes.Ldarg_0);
        routine.CilMethodBody.Instructions.Add(CilOpCodes.Ret);

        return routine;
    }

    private static bool IsFound(uint[] keys, uint key)
    {
        var first = 0;
        var last = keys.Length - 1;
        while (first <= last)
        {
            var middle = (first + last) / 2;
            if (keys[middle] == key) return true;
            if (keys[middle] < key) first = middle + 1;
            else last = middle - 1;
        }

        return false;
    }

    private static PEImage BuildImage()
    {
        var module = ModuleDefinition.FromFile(typeof(ParserTrickTests).Assembly.Location);

        return new ManagedPEImageBuilder().CreateImage(module).ConstructedImage!;
    }

    private static List<string> ReadNames(PEImage image)
    {
        var metadata = image.DotNetDirectory!.Metadata!;
        var tables = metadata.GetStream<TablesStream>();
        var strings = metadata.GetStream<StringsStream>();

        return [.. tables.GetTable<TypeDefinitionRow>().Select(row => strings.GetStringByIndex(row.Name)!.Value)];
    }

    private static bool IsSorted(IEnumerable<uint> keys)
    {
        var last = 0u;
        foreach (var key in keys)
        {
            if (key < last) return false;
            last = key;
        }

        return true;
    }
}
