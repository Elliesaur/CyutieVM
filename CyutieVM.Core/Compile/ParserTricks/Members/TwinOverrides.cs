using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Collections;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Compile.Shaping.Engine;

namespace CyutieVM.Core.Compile.ParserTricks.Members;

/// <summary>
///     Moves the code of engine routines into a second override that the runtime runs. Reflection lists only the first
///     one as a decoy. Misplaced rows name the decoy as the override until a library that saves the file sorts them.
/// </summary>
internal sealed class TwinOverrides : ImageTrick
{
    private const int Most = 48;

    private const int OfOneType = 8;

    /// <summary>
    ///     How many more rows of the unused type there are than misplaced rows. This makes the search of the runtime
    ///     end among them.
    /// </summary>
    private const int Beyond = 16;

    private const MethodAttributes Overriding = MethodAttributes.Assembly | MethodAttributes.Virtual
                                          | MethodAttributes.HideBySig;

    public override string Name => "twin-overrides";

    public override ParserTrickLayer Layer => ParserTrickLayer.Members;

    public override void Prepare(ModuleEditor module)
    {
        var found = module.FindOwners().SelectMany(type => type.Methods)
            .Where(method => CanMove(method) && module.CanMove(method) && !module.Often.Contains(method))
            .ToArray();
        module.Random.Shuffle(found);
        List<TypeDefinition> types = [];
        foreach (var methods in found.Take(Most).Chunk(OfOneType)) types.Add(Move(module, methods));

        if (types.Count == 0) return;

        var unused = AddType(module, types[0].Name!.ToString(), types[0].BaseType!, null);
        foreach (var (slot, decoy) in types[0].MethodImplementations.Select(one => (one.Declaration!, one.Body!)))
            unused.MethodImplementations.Add(new MethodImplementation(
                slot, AddDecoy(module, unused, decoy.Name!.ToString(), Overriding, (MethodSignature)decoy.Signature!)));

        module.Note([.. types.Append(unused).Select(type => type.Methods[0])]);
    }

    public override void Apply(ImageEditor image)
    {
        foreach (var decoy in image.Decoys.Except(image.Twins.Values).Order())
            image.Offer(new MetadataToken(TableIndex.Method, decoy));

        Misplace(image);
    }

    private static void Misplace(ImageEditor image)
    {
        var types = image.Rows<TypeDefinitionRow>();
        var noted = image.Noted;
        var owners = Enumerable.Range(1, types.Count).Select(type => (uint)type)
            .Where(type => noted.Contains(types[(int)type - 1].MethodList)).ToList();
        if (owners.Count == 0) return;

        // The runtime searches this table by bisection. It misses the rows at the end while the unused type has more
        // rows than they do and the highest number. A program with rows of a higher number has no place for them.
        var rows = image.Rows<MethodImplementationRow>();
        var unused = rows.Where(row => row.Class == owners[^1]).ToList();
        var misplaced = rows.Where(row => row.Class != owners[^1] && owners.Contains(row.Class)).ToList();
        var others = rows.Where(row => !owners.Contains(row.Class)).ToList();
        rows.Clear();
        foreach (var row in others) rows.Add(row);
        if (others.Any(row => row.Class > owners[^1])) return;

        for (var at = 0; at < misplaced.Count + Beyond; at++) rows.Add(unused[at % unused.Count]);
        foreach (var row in misplaced) rows.Add(row);

        uint[] offered = [(uint)others.Count + 1, (uint)rows.Count];
        foreach (var row in offered)
            image.OfferBytes(facts => facts.Row(new MetadataToken(TableIndex.MethodImpl, row)));
    }

    // A call that takes the place of its caller has to stay in the caller.
    private static bool CanMove(MethodDefinition method)
    {
        return method is { IsStatic: true, IsConstructor: false, GenericParameters.Count: 0 }
               && method.CilMethodBody is { } body
               && body.Instructions.All(one => one.OpCode.Code is not (CilCode.Tailcall or CilCode.Jmp));
    }

    private static TypeDefinition Move(ModuleEditor module, IReadOnlyList<MethodDefinition> methods)
    {
        var like = methods[0].DeclaringType!.Name!.ToString();
        var words = module.Module.CorLibTypeFactory;
        var parent = AddType(module, like, words.Object.ToTypeDefOrRef(), null);
        var type = AddType(module, like, parent, parent.Methods[0]);
        var creates = type.Methods[0];
        var kept = new FieldDefinition(
            module.DrawName(like), FieldAttributes.Assembly | FieldAttributes.Static, parent.ToTypeSignature());
        type.Fields.Add(kept);

        var start = type.GetOrCreateStaticConstructor().CilMethodBody!.Instructions;
        start.InsertRange(0,
        [
            new CilInstruction(CilOpCodes.Newobj, creates), new CilInstruction(CilOpCodes.Stsfld, kept)
        ]);

        foreach (var method in methods)
        {
            var name = module.DrawName(like);
            var signature = MethodSignature.CreateInstance(
                method.Signature!.ReturnType, method.Signature.ParameterTypes);
            var slot = AddDecoy(module, parent, name, Overriding | MethodAttributes.NewSlot, signature);
            type.MethodImplementations.Add(
                new MethodImplementation(slot, AddDecoy(module, type, name, Overriding, signature)));

            var last = new MethodDefinition(name, Overriding, signature) { ImplAttributes = method.ImplAttributes };
            type.Methods.Add(last);
            Take(method, last);
            module.AddMove(method, last);

            var body = new CilMethodBody();
            method.CilMethodBody = body;
            body.Instructions.Add(CilOpCodes.Ldsfld, kept);
            foreach (var parameter in method.Parameters) body.Instructions.Add(CilOpCodes.Ldarg, parameter);
            body.Instructions.Add(CilOpCodes.Callvirt, slot);

            // The runtime can turn a call right before a return into a jump. The engine takes that for a hook.
            body.Instructions.Add(CilOpCodes.Nop);
            body.Instructions.Add(CilOpCodes.Ret);
            body.Instructions.OptimizeMacros();
        }

        return type;
    }

    private static TypeDefinition AddType(
        ModuleEditor module, string like, ITypeDefOrRef parent, MethodDefinition? creates)
    {
        var words = module.Module.CorLibTypeFactory;
        var type = new TypeDefinition(RuntimeRenamer.Marker, module.DrawName(like), TypeAttributes.NotPublic, parent);
        module.Module.TopLevelTypes.Add(type);

        var constructor = MethodDefinition.CreateConstructor(module.Module);
        constructor.CilMethodBody = new CilMethodBody();
        constructor.CilMethodBody.Instructions.AddRange(
        [
            new CilInstruction(CilOpCodes.Ldarg_0),
            new CilInstruction(CilOpCodes.Call, (IMethodDescriptor?)creates ?? words.Object.ToTypeDefOrRef()
                .CreateMemberReference(".ctor", MethodSignature.CreateInstance(words.Void))),
            new CilInstruction(CilOpCodes.Ret)
        ]);
        type.Methods.Add(constructor);

        return type;
    }

    private static MethodDefinition AddDecoy(
        ModuleEditor module, TypeDefinition type, string name, MethodAttributes attributes, MethodSignature signature)
    {
        var decoy = new MethodDefinition(name, attributes, signature);
        type.Methods.Add(decoy);
        DecoyBodies.Write(decoy, module.Random);
        module.AddDecoy(decoy);

        return decoy;
    }

    private static void Take(MethodDefinition from, MethodDefinition to)
    {
        var body = from.CilMethodBody!;
        body.Instructions.ExpandMacros();
        foreach (var instruction in body.Instructions)
            if (instruction.Operand is Parameter parameter)
                instruction.Operand = to.Parameters[parameter.Index];

        from.CilMethodBody = null;
        to.CilMethodBody = body;
        body.Instructions.OptimizeMacros();
    }
}
