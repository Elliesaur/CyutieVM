using System.Buffers.Binary;
using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Metadata.Tables;

namespace CyutieVM.Core.Generate.Emit.Keys;

/// <summary>Represents the readings an engine makes of what the runtime worked out from its metadata.</summary>
internal sealed class FactReadings
{
    private const string Purpose = "fact-site";

    private const int Kinds = 3;

    private const int TypesNamed = 2;

    private const int MethodsNamed = 4;

    private const int FieldsNamed = 3;

    private const int SignaturesRead = 5;

    private const int Constants = 6;

    private readonly IlTarget _target;
    private readonly KeySchedule _keys;
    private readonly List<FactSite> _sites = [];
    private readonly List<TokenSite> _tokens = [];
    private readonly List<SignatureSite> _signatures = [];

    public FactReadings(IlTarget target, KeySchedule keys)
    {
        _target = target;
        _keys = keys;
    }

    public IReadOnlyList<FactSite> Sites => _sites;

    private ModuleDefinition Module =>
        _target.Holder.DeclaringModule ?? throw new EmissionException("This engine's holder belongs to no module.");

    /// <summary>Draws one more site of the next kind in turn.</summary>
    public FactSite Add(IReadOnlyList<MethodDefinition> methods)
    {
        var drawn = _keys.Subkey($"{Purpose}/{_sites.Count}/v1", FactSite.DrawnBytes + sizeof(int));
        var draw = new Random(BinaryPrimitives.ReadInt32LittleEndian(drawn.AsSpan(FactSite.DrawnBytes)));
        var known = ReadingFields.Known(_target);

        FactSite site = draw.Next(Kinds) switch
        {
            0 => AddTokens(methods, known, drawn, draw),
            1 => AddSignatures(methods, known, drawn, draw),
            _ => AddConstants(known, drawn, draw)
        };
        _sites.Add(site);

        return site;
    }

    /// <summary>Writes the records of the sites whose facts are only known once the image is built.</summary>
    public void Fill(
        Func<IMetadataMember, int> token, Func<IMetadataMember, byte[]> signature,
        Func<FieldDefinition, byte[]> data)
    {
        foreach (var site in _tokens)
            BinaryPrimitives.WriteUInt64LittleEndian(data(site.Record), site.Correct(token));

        foreach (var site in _signatures)
            BinaryPrimitives.WriteUInt64LittleEndian(data(site.Record), site.Correct(signature));
    }

    private static List<T> Take<T>(IReadOnlyList<T> from, int count, Random draw)
    {
        List<T> left = [.. from];
        List<T> taken = [];
        while (taken.Count < count && left.Count > 0)
        {
            var at = draw.Next(left.Count);
            taken.Add(left[at]);
            left.RemoveAt(at);
        }

        return taken;
    }

    // A private or generic member cannot be referred to from every routine.
    private static List<TypeDefinition> TypesOf(IReadOnlyList<MethodDefinition> methods)
    {
        return
        [
            .. methods.Select(method => method.DeclaringType!)
                .Distinct()
                .Where(type => !type.IsNestedPrivate && type.GenericParameters.Count == 0)
        ];
    }

    private static List<FieldDefinition> FieldsOf(IReadOnlyList<TypeDefinition> types)
    {
        return
        [
            .. types.SelectMany(type => type.Fields)
                .Where(field => !field.IsPrivate && !field.IsLiteral)
        ];
    }

    // A signature that names a type contains the row of that type.
    private static bool NamesType(IMetadataMember member)
    {
        return member switch
        {
            FieldDefinition field => field.Signature?.FieldType is TypeDefOrRefSignature,
            MethodDefinition method => method.Signature is { } signature
                                       && (signature.ReturnType is TypeDefOrRefSignature
                                           || signature.ParameterTypes.Any(type => type is TypeDefOrRefSignature)),
            _ => false
        };
    }

    private TokenSite AddTokens(
        IReadOnlyList<MethodDefinition> methods, FieldDefinition known, byte[] drawn, Random draw)
    {
        var types = TypesOf(methods);
        List<IMetadataMember> members =
        [
            .. Take(types, TypesNamed, draw),
            .. Take(Named(methods), MethodsNamed, draw),
            .. Take(FieldsOf(types), FieldsNamed, draw)
        ];

        var site = new TokenSite(members, ReadingFields.Record(_target), known, drawn);
        _tokens.Add(site);

        return site;
    }

    private SignatureSite AddSignatures(
        IReadOnlyList<MethodDefinition> methods, FieldDefinition known, byte[] drawn, Random draw)
    {
        List<IMetadataMember> all = [.. Named(methods), .. FieldsOf(TypesOf(methods))];
        List<IMetadataMember> members = Take(all.Where(NamesType).ToList(), SignaturesRead, draw);
        members.AddRange(Take(all.Except(members).ToList(), SignaturesRead - members.Count, draw));

        var site = new SignatureSite(members, ReadingFields.Record(_target), known, drawn);
        _signatures.Add(site);

        return site;
    }

    private static List<MethodDefinition> Named(IReadOnlyList<MethodDefinition> methods)
    {
        return
        [
            .. methods.Where(method => !method.IsPrivate && method.GenericParameters.Count == 0
                                       && method.DeclaringType!.GenericParameters.Count == 0
                                       && !method.DeclaringType.IsNestedPrivate)
        ];
    }

    private ConstantSite AddConstants(FieldDefinition known, byte[] drawn, Random draw)
    {
        var holder = new TypeDefinition(
            null,
            _target.NextName(),
            TypeAttributes.NestedAssembly | TypeAttributes.Sealed | TypeAttributes.Abstract,
            Module.CorLibTypeFactory.Object.ToTypeDefOrRef());
        _target.Holder.NestedTypes.Add(holder);

        List<ulong> values = [];
        for (var made = 0; made < Constants; made++)
        {
            var value = unchecked((ulong)draw.NextInt64(long.MinValue, long.MaxValue));
            values.Add(value);
            holder.Fields.Add(new FieldDefinition(
                _target.NextName(),
                FieldAttributes.Assembly | FieldAttributes.Static | FieldAttributes.Literal
                | FieldAttributes.HasDefault,
                Module.CorLibTypeFactory.Int64)
            {
                Constant = new Constant(
                    ElementType.I8, new DataBlobSignature(BitConverter.GetBytes(value)))
            });
        }

        return new ConstantSite(holder, values, known, drawn);
    }
}
