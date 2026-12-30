using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Metadata.Tables;

namespace CyutieVM.Core.Compile.ParserTricks.Members;

/// <summary>
///     Puts a decoy of the same signature in front of engine routines and calls each routine by member reference. The
///     runtime takes the last member that fits and a reader takes the first. A second decoy covers signatures with a
///     number in them.
/// </summary>
internal sealed class TwinMethods : ImageTrick
{
    private const int Most = 4000;

    private const MethodAttributes Bound = MethodAttributes.Virtual | MethodAttributes.SpecialName
                                           | MethodAttributes.RuntimeSpecialName | MethodAttributes.PInvokeImpl;

    private static readonly IReadOnlyDictionary<ElementType, string> Numbers = new Dictionary<ElementType, string>
    {
        [ElementType.Boolean] = nameof(Boolean),
        [ElementType.I4] = nameof(Int32),
        [ElementType.U4] = nameof(UInt32),
        [ElementType.I8] = nameof(Int64),
        [ElementType.U8] = nameof(UInt64)
    };

    public override string Name => "twin-methods";

    public override ParserTrickLayer Layer => ParserTrickLayer.Members;

    public override void Prepare(ModuleEditor module)
    {
        var found = module.FindOwners().SelectMany(type => type.Methods).Where(HasTwin).ToArray();
        module.Random.Shuffle(found);
        List<MethodDefinition> spelled = [];
        foreach (var method in found.Take(Most))
        {
            var decoy = new MethodDefinition(method.Name, method.Attributes, method.Signature);
            method.DeclaringType!.Methods.Insert(method.DeclaringType.Methods.IndexOf(method), decoy);
            DecoyBodies.Write(decoy, module.Random);
            module.AddTwin(method, decoy);

            // The format forbids a reference to a member with this access but the runtime accepts one.
            method.Attributes &= ~MethodAttributes.MemberAccessMask;
            if (!HasNumber(method.Signature!)) continue;

            var follows = new MethodDefinition(method.Name, decoy.Attributes, method.Signature);
            method.DeclaringType.Methods.Insert(method.DeclaringType.Methods.IndexOf(method) + 1, follows);
            DecoyBodies.Write(follows, module.Random);
            spelled.Add(follows);
        }

        module.Note(spelled);
    }

    public override void Apply(ImageEditor image)
    {
        if (image.Twins.Count == 0) return;

        var methods = image.Rows<MethodDefinitionRow>();
        var types = image.Rows<TypeDefinitionRow>();
        Dictionary<MetadataToken, MetadataToken> references = [];
        var owner = 1;
        foreach (var (method, decoy) in image.Twins.OrderBy(twin => twin.Key))
        {
            while (owner < types.Count && types[owner].MethodList <= method) owner++;

            // Another trick may have changed both since.
            var row = methods[(int)method - 1];
            ref var first = ref methods.GetRowRef(decoy);
            (first.Name, first.Signature) = (row.Name, row.Signature);
            references[new MetadataToken(TableIndex.Method, method)]
                = image.Refer((uint)owner, row.Name, row.Signature);
            image.Offer(new MetadataToken(TableIndex.Method, decoy));
        }

        image.Redirect(references);
        foreach (var follows in image.Noted.Order())
        {
            var routine = methods[(int)follows - 2];
            var signature = image.AddBlob(Spell(image, image.ReadBlob(routine.Signature)));
            ref var last = ref methods.GetRowRef(follows);
            (last.Name, last.Signature) = (routine.Name, signature);
        }
    }

    private static bool HasNumber(MethodSignature signature)
    {
        var types = signature.ParameterTypes.Prepend(signature.ReturnType).ToList();

        return types.All(type => type is CorLibTypeSignature)
               && types.Any(type => Numbers.ContainsKey(type.ElementType));
    }

    private static byte[] Spell(ImageEditor image, byte[] signature)
    {
        // Each type is one byte after the calling convention and the parameter count. A type token follows each custom
        // modifier.
        var at = 1;
        ImageEditor.Decompress(signature, ref at);
        while (!Numbers.ContainsKey((ElementType)signature[at]))
            if ((ElementType)signature[at++] is ElementType.CModOpt or ElementType.CModReqD)
                ImageEditor.Decompress(signature, ref at);

        var type = image.AddCoreType("System", Numbers[(ElementType)signature[at]]);

        return
        [
            .. signature[..at], (byte)ElementType.ValueType, .. image.EncodeType(TableIndex.TypeRef, type),
            .. signature[(at + 1)..]
        ];
    }

    private static bool HasTwin(MethodDefinition method)
    {
        return (method.Attributes & Bound) == 0
               && method is { IsStatic: true, IsPublic: false, GenericParameters.Count: 0, CilMethodBody: not null };
    }
}
