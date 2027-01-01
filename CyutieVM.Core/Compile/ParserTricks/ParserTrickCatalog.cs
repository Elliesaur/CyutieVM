using System.Text;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Compile.ParserTricks.Bodies;
using CyutieVM.Core.Compile.ParserTricks.Loader;
using CyutieVM.Core.Compile.ParserTricks.Members;
using CyutieVM.Core.Compile.ParserTricks.Numbers;

namespace CyutieVM.Core.Compile.ParserTricks;

internal static class ParserTrickCatalog
{
    private const string Every = "all";

    private static readonly byte[] NoArguments = [0x20, 0x00, 0x01];

    public static IReadOnlyList<ParserTrick> Tricks { get; } =
    [
        // Tricks that read the program's own signatures to rewrite them come before those that break them. The data is
        // retyped first because the references to its fields contain their signatures.
        new StructData(),
        new DoubledData(),
        new TwinOverrides(),
        new SpelledMembers(),
        new TwinMethods(),
        new OneName(),
        new LiveReferences(),
        new LoopingPointers(),
        new MissingTypeModifier(),
        new HiddenMethods(),
        new ShortBodies(),
        new HiddenTypes(),
        new DoublingParameters(),

        new RuntimeVersion(),
        new HeaderSize(),
        new SharedResources(),
        new TargetFramework("framework-short", [1]),
        new TargetFramework("framework-version", EncodeAttribute(".NETCoreApp,Version=v99999999999.0")),
        new TargetFramework("framework-long", EncodeAttribute(new string('a', 300000))),
        new ModuleAttribute("module-arity", CreateTypeValue("System.Nullable`1[[A],[B]]")),
        new ModuleAttribute("module-depth", CreateDeepValue(60000)),
        new SharedAssemblyNames(),
        new SharedAttributeNames(),
        new SharedReferences(),
        new SharedKeys(),
        new DeepNamespace(),
        new ModuleRows(),
        new ExtraStream("short-stream", "#Pdb", false),
        new ExtraStream("long-stream", new string('a', 31), true),

        new MissingModifier(),
        new LoopingTypes(),
        new LoopingReferences(),
        new ManyModifiers(),
        new DoublingTypes(),
        new UnusedModifier("modifier-element", [0x17]),
        new UnusedModifier("modifier-count", [0x1B, 0x00, 0xDF, 0xFF, 0xFF, 0xFF, 0x01]),
        new UnusedModifier("modifier-rank", [0x14, 0x08, 0x41, 0x00, 0x00]),
        new UnusedModifier("modifier-pointer", [0x1B, 0x06, 0x08]),
        new ShortLocals(),

        new NestedTypes("nested-types", 5000),
        new NestedTypes("nested-types-deep", 20000),
        new LongInheritance(),
        new LongConstraints(),
        new WideGeneric(),
        new LoopingExport(),
        new DeepArray(),
        new NestedModule(),
        new HiddenNesting(),

        new UnusedAttribute("attribute-depth", [0x20, 0x01, 0x01, 0x1C], CreateDeepValue(20000)),
        new UnusedAttribute("attribute-name-depth", TakeType, CreateDeepName(60000)),
        new UnusedAttribute("attribute-enum", TakeMissingEnum, [1, 0, 5, 0, 0, 0, 0, 0]),
        new UnusedAttribute("attribute-own-enum", TakeOwnEnum, [1, 0, 0, 0, 0, 0, 0, 0, 0, 0], false),
        new UnusedAttribute("attribute-arity", TakeType, EncodeAttribute("A`999999999")),
        new UnusedAttribute("attribute-parameter", [0x20, 0x01, 0x01, 0x13, 0xDF, 0xFF, 0xFF, 0xFF], [1, 0, 0, 0]),
        new UnusedAttribute("attribute-prolog", NoArguments, [2, 0, 0, 0]),
        new UnusedAttribute("attribute-kind", NoArguments, [1, 0, 1, 0, 0x55, 8, 1, (byte)'x', 0, 0, 0, 0]),
        new UnusedAttribute("attribute-bracket", TakeType, EncodeAttribute("A[")),
        new UnusedAttribute(
            "attribute-length", [0x20, 0x01, 0x01, 0x1D, 0x08], [1, 0, 0xF0, 0xFF, 0xFF, 0x7F, 0, 0]),

        new BadNullability("nullable-types", TableIndex.TypeDef, "NullableContextAttribute"),
        new BadNullability("nullable-methods", TableIndex.Method, "NullableContextAttribute"),
        new BadNullability("nullable-fields", TableIndex.Field, "NullableAttribute"),
        new UnusedProperty("property-method", [0x00, 0x00, 0x08]),
        new UnusedProperty("property-field", [0x06, 0x00, 0x08]),
        new MissingSignature(),
        new ReferencedOverride(),
        new BadPermission(),
        new EmptyMarshalling(),
        new ExtraParameter(),
        new MissingEvents(),
        new MissingInterface(),

        new ReversedFields(),
        new ExpandingStatic(),
        new RepeatedResource(),
        new EmptyResource(),
        new SharedAttributes(),
        new SharedSignatures(),
        new AlternatingFields(),
        new AlternatingParameters(),
        new SharedNames(),

        new UnusedBody("looping-handler", ParserTrickLayer.Handlers, BodyShapes.WriteLoopingHandler),
        new UnusedBody("last-handler", ParserTrickLayer.Handlers, BodyShapes.WriteLastHandler, value => ~value),
        new UnusedBody(
            "sleeping-handler", ParserTrickLayer.Handlers, BodyShapes.WriteSleepingHandler, value => ~value),
        new UnusedBody("nested-handlers", ParserTrickLayer.Handlers, BodyShapes.WriteHandlers),
        new UnusedBody("many-operators", ParserTrickLayer.Bodies, BodyShapes.WriteOperators, BodyShapes.CountOperators),
        new UnusedBody("many-prefixes", ParserTrickLayer.Bodies, BodyShapes.WritePrefixes, value => ~value),
        new UnusedBody("many-locals", ParserTrickLayer.Bodies, BodyShapes.WriteLocals),
        new UnusedBody("split-sum", ParserTrickLayer.Bodies, BodyShapes.WriteSplitSum, BodyShapes.CountSplitSum),
        new UnusedBody("nested-calls", ParserTrickLayer.Bodies, BodyShapes.WriteCalls),
        new UnusedBody("many-branches", ParserTrickLayer.Bodies, BodyShapes.WriteBranches),
        new UnusedBody("nested-loops", ParserTrickLayer.Bodies, BodyShapes.WriteLoops),
        new UnusedBody("missing-call", ParserTrickLayer.Bodies, BodyShapes.WriteMissingCall),
        new UnusedBody("negative-switch", ParserTrickLayer.Bodies, BodyShapes.WriteNegativeSwitch),
        new UnusedBody("copied-switch", ParserTrickLayer.Bodies, BodyShapes.WriteCopiedSwitch, value => ~value),
        new SharedBodies(),
        new CountedLocals(),

        new OddClauses(),
        new LongHeaders(),

        // These read code that the tricks above may have changed. Nothing can read it once the last one has run.
        new HiddenHandlers(),
        new InnerBranch(),
        new StaleCalls(),

        new BooleanNumber(),
        new MixedNumber(),
        new PointerNumber(),
        new BooleanBranch(),
        new ReferenceBranch(),
        new SingleBranch()
    ];

    public static IReadOnlyList<string> Parse(IEnumerable<string> selection)
    {
        HashSet<string> selected = new(StringComparer.Ordinal);
        foreach (var entry in selection)
        {
            var name = entry.Trim();
            var matches = Tricks
                .Where(trick => name == trick.Name
                                || (trick.KeepsReflection && (name == Every || name == LayerName(trick))))
                .ToList();
            if (matches.Count == 0)
                throw new NotSupportedException(
                    $"'{name}' is not a parser trick. The tricks are "
                    + $"{string.Join(", ", Tricks.Select(trick => trick.Name))}. '{Every}' or a layer "
                    + $"({string.Join(", ", Tricks.Select(LayerName).Distinct())}) selects several.");

            selected.UnionWith(matches.Select(trick => trick.Name));
        }

        return [.. Tricks.Select(trick => trick.Name).Where(selected.Contains)];
    }

    private static byte[] EncodeAttribute(string text)
    {
        return [1, 0, .. ImageEditor.Compress(text.Length), .. Encoding.ASCII.GetBytes(text), 0, 0];
    }

    /// <summary>Encodes an attribute value that contains a <see cref="Type" /> as an <see cref="object" />.</summary>
    private static byte[] CreateTypeValue(string name)
    {
        return [1, 0, 0x50, .. ImageEditor.Compress(name.Length), .. Encoding.ASCII.GetBytes(name), 0, 0];
    }

    /// <summary>Creates the value of an attribute that contains nested object arrays.</summary>
    private static byte[] CreateDeepValue(int depth)
    {
        byte[] array = [0x1D, 0x51, 1, 0, 0, 0];

        return [1, 0, .. Enumerable.Repeat(array, depth).SelectMany(level => level), 8, 1, 0, 0, 0, 0, 0];
    }

    private static byte[] CreateDeepName(int depth)
    {
        var name = new StringBuilder().Insert(0, "A`1[[", depth).Append('B').Insert(5 * depth + 1, "]]", depth);

        return EncodeAttribute(name.ToString());
    }

    private static byte[] TakeType(ImageEditor image)
    {
        return [0x20, 0x01, 0x01, 0x12, .. image.EncodeType(TableIndex.TypeRef, image.AddCoreType("System", "Type"))];
    }

    private static byte[] TakeMissingEnum(ImageEditor image)
    {
        return [0x20, 0x01, 0x01, 0x11, .. image.EncodeType(TableIndex.TypeRef, image.AddMissingType())];
    }

    /// <summary>
    ///     Returns the signature of a constructor that takes an enum whose underlying type is the enum itself.
    /// </summary>
    private static byte[] TakeOwnEnum(ImageEditor image)
    {
        var parent = image.Encode(
            CodedIndex.TypeDefOrRef, TableIndex.TypeRef, image.AddCoreType("System", nameof(Enum)));
        var type = image.EncodeType(TableIndex.TypeDef, image.AddType(extends: parent));
        image.Add(new FieldDefinitionRow(
            FieldAttributes.Public | FieldAttributes.SpecialName | FieldAttributes.RuntimeSpecialName,
            image.AddString("value__"), image.AddBlob([0x06, 0x11, .. type])));

        return [0x20, 0x01, 0x01, 0x11, .. type];
    }

    private static string LayerName(ParserTrick trick)
    {
        return trick.Layer.ToString().ToLowerInvariant();
    }
}
