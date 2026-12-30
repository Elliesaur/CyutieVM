using System.Buffers.Binary;
using AsmResolver;
using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;

namespace CyutieVM.Core.Generate.Emit.Keys;

/// <summary>Reads facts from the runtime one at a time.</summary>
internal sealed class RuntimeFactReadings
{
    private const string Purpose = "runtime-fact";

    private const int LeastSize = 32;

    private const int SizeSpan = 2000;

    private const int FieldsInOrder = 5;

    private const int LeastWords = 16;

    private const int WordSpan = 48;

    private readonly IlTarget _target;
    private readonly KeySchedule _keys;
    private readonly IReadOnlyDictionary<RuntimeFact, MethodDefinition> _asks;
    private readonly CallForms _calls;
    private readonly List<RuntimeFactSite> _sites = [];

    public RuntimeFactReadings(
        IlTarget target, KeySchedule keys, IReadOnlyDictionary<RuntimeFact, MethodDefinition> asks, CallForms calls)
    {
        _target = target;
        _keys = keys;
        _asks = asks;
        _calls = calls;
    }

    public IReadOnlyList<RuntimeFactSite> Sites => _sites;

    private ModuleDefinition Module =>
        _target.Holder.DeclaringModule ?? throw new EmissionException("This engine's holder belongs to no module.");

    public RuntimeFactSite Add(RuntimeFact fact, IReadOnlyList<MethodDefinition> methods)
    {
        var drawn = _keys.Subkey($"{Purpose}/{_sites.Count}/v1", FactSite.DrawnBytes + sizeof(int));
        var draw = new Random(BinaryPrimitives.ReadInt32LittleEndian(drawn.AsSpan(FactSite.DrawnBytes)));
        var known = new FieldDefinition(_target.NextName(), EngineAccess.Field, Module.CorLibTypeFactory.Int64);
        _target.Holder.Fields.Add(known);

        var record = AddData(_target.Holder, 0);
        var token = fact is RuntimeFact.String or RuntimeFact.Member ? AddData(_target.Holder, 0) : null;
        var site = new RuntimeFactSite(
            fact, Subject(fact, methods[draw.Next(methods.Count)], record, draw), record, token, known, drawn)
        {
            Asks = _calls.Copy(_asks[fact], FactSite.FormOf(drawn))
        };
        _sites.Add(site);

        return site;
    }

    /// <summary>Lays every field that is read by value over the code of the routine its site is about.</summary>
    public IReadOnlySet<uint> Overlay(ImageFacts image)
    {
        return _sites.Where(site => site.Fact is RuntimeFact.Data or RuntimeFact.Array)
            .Select(site => image.Overlay(site.About.Field, site.About.Method))
            .ToHashSet();
    }

    public void Fill(ImageFacts image)
    {
        foreach (var site in _sites)
        {
            if (site.Token is { } token)
                image.Write(token, site.About.Text is { } text
                    ? image.StringToken(text)
                    : (ulong)image.Token(site.About.Method));

            image.Write(site.Record, site.Correct(image.Of(site)));
        }
    }

    // The site gets members nothing else uses. A rewriter that keeps only reachable members drops them.
    private (TypeDefinition Type, MethodDefinition Method, FieldDefinition Field, string? Text) Subject(
        RuntimeFact fact, MethodDefinition routine, FieldDefinition record, Random draw)
    {
        switch (fact)
        {
            case RuntimeFact.Data or RuntimeFact.Array:
                return (_target.Holder, routine, AddOverlay(draw), null);
            case RuntimeFact.String:
                return (_target.Holder, routine, record, _target.NextName() + _target.NextName());
            case RuntimeFact.Attribute:
                return (AddAttributed(draw), routine, record, null);
            case RuntimeFact.Default:
                return (_target.Holder, AddDefaulted(draw), record, null);
            case RuntimeFact.Import:
                return (_target.Holder, AddImport(), record, null);
            case RuntimeFact.Layout:
                return (AddLaidOut(draw), routine, record, null);
            case RuntimeFact.Order:
                return (AddOrdered(), routine, record, null);
            default:
                return (_target.Holder, routine, record, null);
        }
    }

    private TypeDefinition AddType(bool isStruct)
    {
        var type = new TypeDefinition(
            null,
            _target.NextName(),
            TypeAttributes.NestedAssembly | TypeAttributes.Sealed
            | (isStruct ? TypeAttributes.ExplicitLayout : TypeAttributes.Abstract),
            isStruct
                ? Module.DefaultImporter.ImportType(typeof(ValueType))
                : Module.CorLibTypeFactory.Object.ToTypeDefOrRef());
        _target.Holder.NestedTypes.Add(type);

        return type;
    }

    private FieldDefinition AddData(TypeDefinition owner, long value)
    {
        var data = new FieldDefinition(
            _target.NextName(), EngineAccess.Field | FieldAttributes.HasFieldRva, Module.CorLibTypeFactory.Int64)
        {
            FieldRva = new DataSegment(BitConverter.GetBytes(value))
        };
        owner.Fields.Add(data);

        return data;
    }

    private FieldDefinition AddOverlay(Random draw)
    {
        var size = (LeastWords + draw.Next(WordSpan)) * sizeof(ulong);
        var type = AddType(true);
        type.ClassLayout = new ClassLayout(1, (uint)size);
        var data = new FieldDefinition(
            _target.NextName(), EngineAccess.Field | FieldAttributes.HasFieldRva, type.ToTypeSignature())
        {
            FieldRva = new DataSegment(new byte[size])
        };
        _target.Holder.Fields.Add(data);

        return data;
    }

    private TypeDefinition AddAttributed(Random draw)
    {
        var type = AddType(false);
        var words = Module.CorLibTypeFactory;
        var constructor = Module.DefaultImporter
            .ImportType(typeof(System.ComponentModel.DefaultValueAttribute))
            .CreateMemberReference(".ctor", MethodSignature.CreateInstance(words.Void, [words.Int64]));
        type.CustomAttributes.Add(new CustomAttribute(
            (ICustomAttributeType)constructor,
            new CustomAttributeSignature(
                new CustomAttributeArgument(words.Int64, draw.NextInt64(long.MinValue, long.MaxValue)))));

        return type;
    }

    private MethodDefinition AddDefaulted(Random draw)
    {
        var words = Module.CorLibTypeFactory;
        var method = new MethodDefinition(
            _target.NextName(), EngineAccess.Member, MethodSignature.CreateStatic(words.Void, [words.Int64]));
        method.ParameterDefinitions.Add(new ParameterDefinition(
            1, null, ParameterAttributes.Optional | ParameterAttributes.HasDefault)
        {
            Constant = new Constant(ElementType.I8, new DataBlobSignature(
                BitConverter.GetBytes(draw.NextInt64(long.MinValue, long.MaxValue))))
        });
        method.CilMethodBody = new CilMethodBody();
        method.CilMethodBody.Instructions.Add(CilOpCodes.Ret);
        AddType(false).Methods.Add(method);

        return method;
    }

    private MethodDefinition AddImport()
    {
        var library = new ModuleReference(_target.NextName());
        Module.ModuleReferences.Add(library);
        var method = new MethodDefinition(
            _target.NextName(), EngineAccess.Member | MethodAttributes.PInvokeImpl,
            MethodSignature.CreateStatic(Module.CorLibTypeFactory.Void))
        {
            ImplementationMap = new ImplementationMap(
                library, _target.NextName(), ImplementationMapAttributes.CallConvWinapi),
            ImplAttributes = MethodImplAttributes.PreserveSig
        };
        AddType(false).Methods.Add(method);

        return method;
    }

    private TypeDefinition AddLaidOut(Random draw)
    {
        var type = AddType(true);
        var size = LeastSize + draw.Next(SizeSpan);
        type.ClassLayout = new ClassLayout(1, (uint)size);
        type.Fields.Add(new FieldDefinition(
            _target.NextName(), FieldAttributes.Assembly, Module.CorLibTypeFactory.Int32)
        {
            FieldOffset = draw.Next(size - sizeof(int))
        });

        return type;
    }

    private TypeDefinition AddOrdered()
    {
        var type = AddType(true);
        type.Attributes = (type.Attributes & ~TypeAttributes.LayoutMask) | TypeAttributes.SequentialLayout;
        for (var made = 0; made < FieldsInOrder; made++)
            type.Fields.Add(new FieldDefinition(
                _target.NextName(), FieldAttributes.Assembly, Module.CorLibTypeFactory.Int32));

        return type;
    }
}
