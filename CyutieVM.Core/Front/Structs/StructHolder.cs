using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;

namespace CyutieVM.Core.Front.Structs;

/// <summary>A class added to the module whose objects contain one value of a struct.</summary>
internal sealed class StructHolder
{
    private readonly Dictionary<MethodDefinition, MethodDefinition> _forwards = new(ReferenceEqualityComparer.Instance);

    private StructHolder(TypeDefinition type, FieldDefinition value, MethodDefinition factory)
    {
        Type = type;
        Value = value;
        Factory = factory;
    }

    public TypeDefinition Type { get; }

    public FieldDefinition Value { get; }

    /// <summary>Gets the static method that takes a value and returns a new object with a copy of it.</summary>
    public MethodDefinition Factory { get; }

    public static StructHolder Declare(ModuleDefinition module, TypeDefinition shape, string name)
    {
        var type = new TypeDefinition(
            null,
            name,
            TypeAttributes.Sealed | TypeAttributes.NotPublic,
            module.DefaultImporter.ImportType(typeof(object)));
        var value = new FieldDefinition("Value", FieldAttributes.Public, new FieldSignature(shape.ToTypeSignature()));
        type.Fields.Add(value);

        var constructor = WriteConstructor(module);
        type.Methods.Add(constructor);

        var factory = WriteFactory(type, shape, constructor, value);
        type.Methods.Add(factory);

        module.TopLevelTypes.Add(type);
        if (type.MetadataToken.Rid == 0) module.TokenAllocator.AssignNextAvailableToken(type);

        return new StructHolder(type, value, factory);
    }

    /// <summary>Returns the method that calls an instance method of the struct on the contained value.</summary>
    public MethodDefinition Forward(MethodDefinition target)
    {
        if (_forwards.TryGetValue(target, out var known)) return known;

        return Forward(
            target, $"{target.Name}On{_forwards.Count}", MethodAttributes.Public | MethodAttributes.HideBySig);
    }

    /// <summary>Gives the holder every interface of the struct and its overrides of the members of object.</summary>
    public void Implement(TypeDefinition shape)
    {
        foreach (var implementation in shape.Interfaces)
            Type.Interfaces.Add(new InterfaceImplementation(implementation.Interface));

        foreach (var target in shape.Methods.Where(IsForwarded).ToList())
            Forward(target, target.Name!, target.Attributes);

        foreach (var implementation in shape.MethodImplementations)
            if (implementation.Body is MethodDefinition body && _forwards.TryGetValue(body, out var forward))
                Type.MethodImplementations.Add(new MethodImplementation(implementation.Declaration, forward));
    }

    private static bool IsForwarded(MethodDefinition method)
    {
        return method is { IsVirtual: true, IsStatic: false, GenericParameters.Count: 0 };
    }

    private MethodDefinition Forward(MethodDefinition target, string name, MethodAttributes attributes)
    {
        var signature = target.Signature!;
        var forward = new MethodDefinition(
            name,
            attributes,
            MethodSignature.CreateInstance(signature.ReturnType, signature.ParameterTypes.ToArray()));
        forward.CilMethodBody = new CilMethodBody();
        var code = forward.CilMethodBody.Instructions;
        code.Add(CilOpCodes.Ldarg_0);
        code.Add(CilOpCodes.Ldflda, Value);
        foreach (var parameter in forward.Parameters) code.Add(CilOpCodes.Ldarg, parameter);

        code.Add(CilOpCodes.Call, target);
        code.Add(CilOpCodes.Ret);
        Type.Methods.Add(forward);

        return _forwards[target] = forward;
    }

    private static MethodDefinition WriteConstructor(ModuleDefinition module)
    {
        var constructor = new MethodDefinition(
            ".ctor",
            MethodAttributes.Public | MethodAttributes.HideBySig | MethodAttributes.SpecialName
            | MethodAttributes.RuntimeSpecialName,
            MethodSignature.CreateInstance(module.CorLibTypeFactory.Void));
        constructor.CilMethodBody = new CilMethodBody();
        var code = constructor.CilMethodBody.Instructions;
        code.Add(CilOpCodes.Ldarg_0);
        code.Add(
            CilOpCodes.Call,
            module.DefaultImporter.ImportMethod(typeof(object).GetConstructor(System.Type.EmptyTypes)!));
        code.Add(CilOpCodes.Ret);

        return constructor;
    }

    private static MethodDefinition WriteFactory(
        TypeDefinition type, TypeDefinition shape, MethodDefinition constructor, FieldDefinition value)
    {
        var factory = new MethodDefinition(
            "Make",
            MethodAttributes.Public | MethodAttributes.Static | MethodAttributes.HideBySig,
            MethodSignature.CreateStatic(type.ToTypeSignature(), new TypeSignature[] { shape.ToTypeSignature() }));
        factory.CilMethodBody = new CilMethodBody();
        var made = new CilLocalVariable(type.ToTypeSignature());
        factory.CilMethodBody.LocalVariables.Add(made);

        var code = factory.CilMethodBody.Instructions;
        code.Add(CilOpCodes.Newobj, constructor);
        code.Add(CilOpCodes.Stloc, made);
        code.Add(CilOpCodes.Ldloc, made);
        code.Add(CilOpCodes.Ldarg_0);
        code.Add(CilOpCodes.Stfld, value);
        code.Add(CilOpCodes.Ldloc, made);
        code.Add(CilOpCodes.Ret);

        return factory;
    }
}
