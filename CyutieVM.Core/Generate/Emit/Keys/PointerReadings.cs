using System.Buffers.Binary;
using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;

namespace CyutieVM.Core.Generate.Emit.Keys;

/// <summary>Reads the image at addresses returned by private members of the core library.</summary>
internal sealed class PointerReadings
{
    /// <summary>The oldest release whose private members are known.</summary>
    public const int Oldest = 10;

    /// <summary>The newest release whose private members are known.</summary>
    public const int Newest = 11;

    private const string Purpose = "pointer-site";

    private const string CoreLibrary = "System.Private.CoreLib";

    private const string Ignores = "IgnoresAccessChecksToAttribute";

    private const string Services = "System.Runtime.CompilerServices";

    private const int Shortest = 32;

    private const int Longest = 224;

    private static readonly byte[] CoreToken = [0x7C, 0xEC, 0x85, 0xD7, 0xBE, 0xA7, 0x79, 0x8E];

    private readonly IlTarget _target;
    private readonly KeySchedule _keys;
    private readonly int _release;
    private readonly List<PointerSite> _sites = [];
    private AssemblyReference? _library;

    public PointerReadings(IlTarget target, KeySchedule keys, int release)
    {
        _target = target;
        _keys = keys;
        _release = release;
    }

    public IReadOnlyList<PointerSite> Sites => _sites;

    private ModuleDefinition Module =>
        _target.Holder.DeclaringModule ?? throw new EmissionException("This engine's holder belongs to no module.");

    public PointerSite Add(PointerRoute route, IReadOnlyList<MethodDefinition> methods)
    {
        var drawn = _keys.Subkey($"{Purpose}/{_sites.Count}/v1", FactSite.DrawnBytes + sizeof(int));
        var draw = new Random(BinaryPrimitives.ReadInt32LittleEndian(drawn.AsSpan(FactSite.DrawnBytes)));
        var site = new PointerSite(ReadingFields.Known(_target), drawn)
        {
            Route = route,
            Length = draw.Next(Shortest, Longest + 1),
            Library = Library(),
            Record = ReadingFields.Record(_target),
            Argument = ReadingFields.Record(_target)
        };
        site.Route.Choose(site, new PointerTargets(_target, methods, draw));
        _sites.Add(site);

        return site;
    }

    public void Fill(ImageParts parts)
    {
        foreach (var site in _sites) site.Fill(parts);
    }

    /// <summary>Lets the module call private members of the core library at run time.</summary>
    public void Expose(ModuleDefinition module)
    {
        var assembly = module.Assembly
                       ?? throw new InvalidOperationException("A module with no assembly cannot bind strictly.");
        if (module.TopLevelTypes.Any(type => type.Namespace == Services && type.Name == Ignores)) return;

        var importer = module.DefaultImporter;
        var factory = module.CorLibTypeFactory;
        var parent = factory.CorLibScope.CreateTypeReference("System", "Attribute").ImportWith(importer);
        var attribute = new TypeDefinition(Services, Ignores, TypeAttributes.Sealed, parent);
        var constructor = MethodDefinition.CreateConstructor(module, [factory.String]);
        var il = constructor.CilMethodBody!.Instructions;
        il.Clear();
        il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Call, new MemberReference(parent, ".ctor", MethodSignature.CreateInstance(factory.Void))
            .ImportWith(importer));
        il.Add(CilOpCodes.Ret);
        attribute.Methods.Add(constructor);
        module.TopLevelTypes.Add(attribute);
        assembly.CustomAttributes.Add(new CustomAttribute(
            constructor,
            new CustomAttributeSignature(new CustomAttributeArgument(factory.String, CoreLibrary))));
    }

    private AssemblyReference Library()
    {
        return _library ??= new AssemblyReference(CoreLibrary, new Version(_release, 0, 0, 0), false, CoreToken)
            .ImportWith(Module.DefaultImporter);
    }
}
