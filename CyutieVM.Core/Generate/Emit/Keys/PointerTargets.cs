using System.Text;
using AsmResolver;
using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Metadata.Tables;

namespace CyutieVM.Core.Generate.Emit.Keys;

/// <summary>Chooses or declares what the sites of one engine read.</summary>
internal sealed class PointerTargets
{
    private const int FewestData = 64;

    private const int MostData = 256;

    private readonly IlTarget _target;

    public PointerTargets(IlTarget target, IReadOnlyList<MethodDefinition> methods, Random draw)
    {
        _target = target;
        Draw = draw;
        Methods =
        [
            .. methods.Where(method => !method.IsPrivate && method.GenericParameters.Count == 0
                                       && method.DeclaringType!.GenericParameters.Count == 0
                                       && !method.DeclaringType.IsNestedPrivate)
        ];
    }

    public Random Draw { get; }

    /// <summary>Gets the routines that any routine may refer to.</summary>
    public IReadOnlyList<MethodDefinition> Methods { get; }

    private ModuleDefinition Module => _target.Holder.DeclaringModule!;

    public MethodDefinition Method()
    {
        return Methods[Draw.Next(Methods.Count)];
    }

    public TypeDefinition Type()
    {
        return Method().DeclaringType!;
    }

    /// <summary>Draws a field that any routine of the engine may refer to.</summary>
    public FieldDefinition Field()
    {
        var fields = Methods.Select(method => method.DeclaringType!).Append(_target.Holder).Distinct()
            .SelectMany(type => type.Fields)
            .Where(field => !field.IsPrivate && !field.IsLiteral && !field.HasFieldRva)
            .ToArray();

        return fields[Draw.Next(fields.Length)];
    }

    public void AddLiteral(PointerSite site)
    {
        var field = new FieldDefinition(
            _target.NextName(),
            FieldAttributes.Assembly | FieldAttributes.Static | FieldAttributes.Literal | FieldAttributes.HasDefault,
            Module.CorLibTypeFactory.String)
        {
            Constant = new Constant(ElementType.String, new DataBlobSignature(Encoding.Unicode.GetBytes(Text())))
        };
        Bearer().Fields.Add(field);
        site.Member = field;
    }

    public void AddImport(PointerSite site)
    {
        var method = new MethodDefinition(
            _target.NextName(),
            EngineAccess.Member | MethodAttributes.PInvokeImpl,
            MethodSignature.CreateStatic(Module.CorLibTypeFactory.Void))
        {
            ImplAttributes = MethodImplAttributes.PreserveSig,
            ImplementationMap = new ImplementationMap(
                new ModuleReference("libc"), Text(), ImplementationMapAttributes.CallConvCdecl)
        };
        Module.ModuleReferences.Add(method.ImplementationMap.Scope!);
        Bearer().Methods.Add(method);
        site.Member = method;
    }

    public void AddProperty(PointerSite site)
    {
        var property = new PropertyDefinition(
            _target.NextName(), 0, PropertySignature.CreateStatic(Module.CorLibTypeFactory.Int32));
        Bearer().Properties.Add(property);
        site.Member = property;
    }

    public void AddEvent(PointerSite site)
    {
        var declared = new EventDefinition(_target.NextName(), 0, Module.CorLibTypeFactory.Object.ToTypeDefOrRef());
        Bearer().Events.Add(declared);
        site.Member = declared;
    }

    public string Text()
    {
        return Convert.ToHexString(BitConverter.GetBytes(Draw.NextInt64()));
    }

    /// <summary>Draws a top level type. Only those have a namespace.</summary>
    public TypeDefinition Outermost()
    {
        var type = Type();
        while (type.DeclaringType is { } outer) type = outer;

        return type;
    }

    public void AddData(PointerSite site)
    {
        var data = new byte[Draw.Next(FewestData, MostData + 1)];
        Draw.NextBytes(data);
        var layout = new TypeDefinition(
            null,
            _target.NextName(),
            TypeAttributes.NestedAssembly | TypeAttributes.Sealed | TypeAttributes.ExplicitLayout,
            Module.DefaultImporter.ImportType(typeof(ValueType)))
        {
            ClassLayout = new ClassLayout(1, (uint)data.Length)
        };
        _target.Holder.NestedTypes.Add(layout);

        var field = new FieldDefinition(
            _target.NextName(), EngineAccess.Field, new FieldSignature(layout.ToTypeSignature()))
        {
            FieldRva = new DataSegment(data),
            HasFieldRva = true
        };
        _target.Holder.Fields.Add(field);
        site.Member = field;
        site.Data = data;
    }

    private TypeDefinition Bearer()
    {
        var bearer = new TypeDefinition(
            null,
            _target.NextName(),
            TypeAttributes.NestedAssembly | TypeAttributes.Sealed | TypeAttributes.Abstract,
            Module.CorLibTypeFactory.Object.ToTypeDefOrRef());
        _target.Holder.NestedTypes.Add(bearer);

        return bearer;
    }
}
