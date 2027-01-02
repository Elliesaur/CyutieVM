using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Collections;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Generate.Emit;

internal sealed partial class IlTarget
{
    private const string Resuming = "System.Runtime.CompilerServices";

    private const string Constructor = ".ctor";

    private const MethodAttributes Implements = MethodAttributes.Public | MethodAttributes.Virtual
        | MethodAttributes.NewSlot | MethodAttributes.Final | MethodAttributes.HideBySig;

    private readonly Dictionary<ApiShape, ModuleNames> _faces = new();
    private readonly Dictionary<ApiMethod, ApiShape> _memberOf = new();

    private IResolutionScope CorLib =>
        _module.CorLibTypeFactory.CorLibScope
        ?? throw new EmissionException("This module has no core library reference and no forced face is reachable.");

    private TypeSignature Nothing => _module.CorLibTypeFactory.Void;

    public ApiShape DeclareInterface(string name, IReadOnlyList<MeaningType> held)
    {
        // The declared name is only this target's record of the face. The type gets a separately chosen name in the
        // module.
        RefusedTwice(name);

        var type = new TypeDefinition(
            Holder.Namespace,
            CreateName(),
            TypeAttributes.NotPublic | TypeAttributes.Sealed | TypeAttributes.BeforeFieldInit,
            _module.CorLibTypeFactory.Object.ToTypeDefOrRef());

        _module.TopLevelTypes.Add(type);

        var fields = Holding(type, held);
        var members = Resumption(type, name, held);

        var declared = new ApiShape(name, held, members);
        _faces[declared] = new ModuleNames(type, CreateMethod(type, held, fields), fields);
        foreach (var member in members) _memberOf[member] = declared;

        return declared;
    }

    public MeaningValue Instance(ApiShape face, IReadOnlyList<MeaningValue> held)
    {
        face.AssertContains(held);
        if (!_faces.TryGetValue(face, out var realised))
            throw new EmissionException($"{face} was not declared by this target.");

        Open.State();

        foreach (var value in held) Load(value);

        Code.Add(new CilInstruction(CilOpCodes.Newobj, realised.Method));

        return Resolve(MeaningType.Reference);
    }

    private void Received(ApiShape face, MethodDefinition method, List<MeaningValue> received)
    {
        var realised = _faces[face];
        for (var at = 0; at < realised.Fields.Count; at++)
        {
            Code.Add(new CilInstruction(CilOpCodes.Ldarg, Receiver(method)));
            Code.Add(new CilInstruction(CilOpCodes.Ldfld, realised.Fields[at]));

            var value = new MeaningValue(_minted++, LifetimeClass.Activation, face.ValueTypes[at]);
            Settle(value);
            received.Add(value);
        }
    }

    private FieldDefinition[] Holding(TypeDefinition type, IReadOnlyList<MeaningType> held)
    {
        var fields = new FieldDefinition[held.Count];
        for (var at = 0; at < held.Count; at++)
        {
            fields[at] = new FieldDefinition(CreateName(), FieldAttributes.Private, Signature(held[at]));

            type.Fields.Add(fields[at]);
        }

        return fields;
    }

    private MethodDefinition CreateMethod(
        TypeDefinition type, IReadOnlyList<MeaningType> held, IReadOnlyList<FieldDefinition> fields)
    {
        var made = new MethodDefinition(
            Constructor,
            MethodAttributes.Public | MethodAttributes.HideBySig | MethodAttributes.SpecialName
            | MethodAttributes.RuntimeSpecialName,
            MethodSignature.CreateInstance(_module.CorLibTypeFactory.Void, [.. held.Select(Signature)]));

        type.Methods.Add(made);
        made.CilMethodBody = new CilMethodBody();

        var code = made.CilMethodBody.Instructions;
        code.Add(new CilInstruction(CilOpCodes.Ldarg, Receiver(made)));
        code.Add(new CilInstruction(
            CilOpCodes.Call,
            new MemberReference(
                _module.CorLibTypeFactory.Object.ToTypeDefOrRef(),
                Constructor,
                MethodSignature.CreateInstance(_module.CorLibTypeFactory.Void))));

        for (var at = 0; at < fields.Count; at++)
        {
            code.Add(new CilInstruction(CilOpCodes.Ldarg, Receiver(made)));
            code.Add(new CilInstruction(CilOpCodes.Ldarg, made.Parameters[at]));
            code.Add(new CilInstruction(CilOpCodes.Stfld, fields[at]));
        }

        code.Add(new CilInstruction(CilOpCodes.Ret));

        return made;
    }

    private IReadOnlyList<ApiMethod> Resumption(
        TypeDefinition type, string name, IReadOnlyList<MeaningType> held)
    {
        var machine = new TypeReference(_module, CorLib, Resuming, "IAsyncStateMachine");
        type.Interfaces.Add(new InterfaceImplementation(machine));

        var shapes = ApiShape.Shapes;

        return
        [
            Member(type, name, held, shapes[0], "MoveNext", []),
            Member(
                type, name, held, shapes[1], "SetStateMachine",
                [machine.ToTypeSignature(false)])
        ];
    }

    private ApiMethod Member(
        TypeDefinition type,
        string name,
        IReadOnlyList<MeaningType> held,
        (string Name, MeaningType? Result, IReadOnlyList<MeaningType> Parameters) shape,
        string called,
        IReadOnlyList<TypeSignature> takes)
    {
        var entry = new ApiMethod(
            $"{name}.{shape.Name}", false, shape.Result, [.. held, .. shape.Parameters]);

        var method = new MethodDefinition(called, Implements, MethodSignature.CreateInstance(Nothing, takes));

        type.Methods.Add(method);

        _routines[entry] = method;
        _order.Add(entry);

        // A framework calls this member to resume an activation. The reachability walk cannot see that call.
        Reaches.Root(entry);

        return entry;
    }

    private static Parameter Receiver(MethodDefinition method)
    {
        return method.Parameters.ThisParameter
               ?? throw new EmissionException(
                   $"The member '{method.Name}' of a face is reached through no receiver.");
    }

    private sealed class ModuleNames
    {
        public ModuleNames(TypeDefinition type, MethodDefinition made, IReadOnlyList<FieldDefinition> fields)
        {
            Type = type;
            Method = made;
            Fields = fields;
        }

        public TypeDefinition Type { get; }

        public MethodDefinition Method { get; }

        public IReadOnlyList<FieldDefinition> Fields { get; }
    }
}
