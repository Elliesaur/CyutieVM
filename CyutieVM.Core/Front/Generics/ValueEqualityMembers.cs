using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;

namespace CyutieVM.Core.Front.Generics;

/// <summary>
///     Gives each program struct that a default equality comparer compares the equality that comparer would use.
/// </summary>
internal sealed class ValueEqualityMembers
{
    private const string CollectionsNamespace = "System.Collections.Generic";

    // The multiplier C# uses to combine the hashes of a record's members.
    private const int HashMultiplier = -1521134295;

    private readonly ModuleDefinition _module;
    private readonly CorLibTypeFactory _corlib;
    private readonly TypeReference _comparer;
    private readonly TypeReference _equatable;

    private ValueEqualityMembers(ModuleDefinition module)
    {
        _module = module;
        _corlib = module.CorLibTypeFactory;
        // These are imported from the types because a reference assembly need not forward them to the core scope.
        _comparer = (TypeReference)module.DefaultImporter.ImportType(typeof(EqualityComparer<>));
        _equatable = (TypeReference)module.DefaultImporter.ImportType(typeof(IEquatable<>));
    }

    public static void Run(ModuleDefinition module)
    {
        var rewrite = new ValueEqualityMembers(module);
        foreach (var compared in rewrite.Compared())
            rewrite.Equate(compared);
    }

    /// <summary>
    ///     Gives a struct the equality and the hash it inherits as its own members. Its boxes are compared with them.
    /// </summary>
    public static void WriteInherited(ModuleDefinition module, TypeDefinition type)
    {
        if (OwnEquals(type) is not null) return;

        var members = new ValueEqualityMembers(module);
        var fields = new MethodDefinition(
            "HasSameFields",
            MethodAttributes.Private | MethodAttributes.HideBySig,
            MethodSignature.CreateInstance(members._corlib.Boolean, [type.ToTypeSignature(true)]));
        fields.CilMethodBody = members.FieldByField(type);
        type.Methods.Add(fields);

        var equals = new MethodDefinition(
            "Equals",
            MethodAttributes.Public | MethodAttributes.Virtual | MethodAttributes.HideBySig,
            MethodSignature.CreateInstance(members._corlib.Boolean, [members._corlib.Object]));
        equals.CilMethodBody = Unboxing(type, fields);
        type.Methods.Add(equals);

        if (!type.Methods.Any(IsOwnHash)) type.Methods.Add(members.WriteHash(type));
    }

    // The structs in the fields of a compared struct are compared too.
    private List<TypeDefinition> Compared()
    {
        List<TypeDefinition> found = [];
        HashSet<TypeDefinition> seen = new(ReferenceEqualityComparer.Instance);
        Queue<TypeDefinition> pending = new();

        foreach (var compared in ComparedDirectly())
            if (seen.Add(compared))
                pending.Enqueue(compared);

        while (pending.TryDequeue(out var compared))
        {
            if (!IsEquatable(compared)) found.Add(compared);

            foreach (var field in Instance(compared))
                if (OwnStruct(field.Signature!.FieldType) is { } held && seen.Add(held))
                    pending.Enqueue(held);
        }

        return found;
    }

    // Structs that a framework collection or query is instantiated over are included because the replacing template
    // compares them.
    private IEnumerable<TypeDefinition> ComparedDirectly()
    {
        foreach (var method in _module.GetAllTypes().SelectMany(type => type.Methods))
        {
            if (method.CilMethodBody is not { } body) continue;

            foreach (var instruction in body.Instructions)
            {
                if (instruction.Operand is not IMethodDescriptor callee) continue;

                if (callee.DeclaringType is TypeSpecification { Signature: GenericInstanceTypeSignature owner }
                    && IsComparing(owner.GenericType))
                    foreach (var argument in owner.TypeArguments)
                        if (OwnStruct(argument) is { } compared)
                            yield return compared;

                if (callee is MethodSpecification { Signature: { } instance }
                    && callee.DeclaringType is { } declaring && IsComparing(declaring))
                    foreach (var argument in instance.TypeArguments)
                        if (OwnStruct(argument) is { } compared)
                            yield return compared;
            }
        }
    }

    private static bool IsComparing(ITypeDescriptor type)
    {
        return type is not TypeDefinition
               && (type.Namespace == CollectionsNamespace || type.IsTypeOf("System.Linq", "Enumerable"));
    }

    private void Equate(TypeDefinition type)
    {
        var self = type.ToTypeSignature(true);
        var contract = new TypeSpecification(new GenericInstanceTypeSignature(_equatable, false, [self]));
        type.Interfaces.Add(new InterfaceImplementation(contract));

        // A typed Equals without the interface becomes its implementation because a duplicate signature is invalid
        // metadata.
        if (TypedEquals(type, self) is { } declared)
        {
            declared.Attributes |= MethodAttributes.Virtual | MethodAttributes.Final | MethodAttributes.NewSlot;
            if (!declared.IsPublic)
            {
                var opened = new GenericParameterSignature(GenericParameterType.Type, 0);
                type.MethodImplementations.Add(new MethodImplementation(
                    new MemberReference(contract, "Equals", MethodSignature.CreateInstance(_corlib.Boolean, [opened])),
                    declared));
            }
        }
        else
        {
            AddEquals(type, self);
        }

        if (!type.Methods.Any(IsOwnHash)) type.Methods.Add(WriteHash(type));
    }

    private MethodDefinition WriteHash(TypeDefinition type)
    {
        return new MethodDefinition("GetHashCode",
            MethodAttributes.Public | MethodAttributes.Virtual | MethodAttributes.HideBySig,
            MethodSignature.CreateInstance(_corlib.Int32))
        {
            CilMethodBody = Hashed(type)
        };
    }

    private void AddEquals(TypeDefinition type, TypeSignature self)
    {
        var equals = new MethodDefinition("Equals",
            MethodAttributes.Public | MethodAttributes.Final | MethodAttributes.Virtual | MethodAttributes.HideBySig
            | MethodAttributes.NewSlot,
            MethodSignature.CreateInstance(_corlib.Boolean, [self]));
        equals.CilMethodBody = OwnEquals(type) is { } own ? Delegating(type, own) : FieldByField(type);
        type.Methods.Add(equals);
        equals.Parameters.PullUpdatesFromMethodSignature();
    }

    // The framework's comparer calls a struct's own Equals(object) when it has one.
    private static CilMethodBody Delegating(TypeDefinition type, MethodDefinition own)
    {
        var body = new CilMethodBody();
        body.Instructions.Add(CilOpCodes.Ldarg_0);
        body.Instructions.Add(CilOpCodes.Ldarg_1);
        body.Instructions.Add(CilOpCodes.Box, type);
        body.Instructions.Add(CilOpCodes.Call, own);
        body.Instructions.Add(CilOpCodes.Ret);

        return body;
    }

    private static CilMethodBody Unboxing(TypeDefinition type, MethodDefinition fields)
    {
        var body = new CilMethodBody();
        var code = body.Instructions;
        var differ = new CilInstruction(CilOpCodes.Ldc_I4_0);
        code.Add(CilOpCodes.Ldarg_1);
        code.Add(CilOpCodes.Isinst, type);
        code.Add(CilOpCodes.Brfalse, new CilInstructionLabel(differ));
        code.Add(CilOpCodes.Ldarg_0);
        code.Add(CilOpCodes.Ldarg_1);
        code.Add(CilOpCodes.Unbox_Any, type);
        code.Add(CilOpCodes.Call, fields);
        code.Add(CilOpCodes.Ret);
        code.Add(differ);
        code.Add(CilOpCodes.Ret);

        return body;
    }

    private CilMethodBody FieldByField(TypeDefinition type)
    {
        var body = new CilMethodBody();
        var code = body.Instructions;
        var differ = new CilInstruction(CilOpCodes.Ldc_I4_0);

        foreach (var field in Instance(type))
        {
            var held = field.Signature!.FieldType;
            if (IsNumbered(held))
            {
                code.Add(CilOpCodes.Ldarg_0);
                code.Add(CilOpCodes.Ldfld, field);
                code.Add(CilOpCodes.Ldarg_1);
                code.Add(CilOpCodes.Ldfld, field);
                code.Add(CilOpCodes.Bne_Un, new CilInstructionLabel(differ));
                continue;
            }

            if (IsFloating(held))
            {
                EqualFloating(code, field, differ);
                continue;
            }

            code.Add(CilOpCodes.Call, Member(held, "get_Default", MethodSignature.CreateStatic(Comparer(Opened()))));
            code.Add(CilOpCodes.Ldarg_0);
            code.Add(CilOpCodes.Ldfld, field);
            code.Add(CilOpCodes.Ldarg_1);
            code.Add(CilOpCodes.Ldfld, field);
            code.Add(CilOpCodes.Callvirt,
                Member(held, "Equals", MethodSignature.CreateInstance(_corlib.Boolean, [Opened(), Opened()])));
            code.Add(CilOpCodes.Brfalse, new CilInstructionLabel(differ));
        }

        code.Add(CilOpCodes.Ldc_I4_1);
        code.Add(CilOpCodes.Ret);
        code.Add(differ);
        code.Add(CilOpCodes.Ret);

        return body;
    }

    // Any hash that agrees with the equality above will do. The framework's hash of a struct is seeded per process.
    private CilMethodBody Hashed(TypeDefinition type)
    {
        var body = new CilMethodBody();
        var code = body.Instructions;
        code.Add(CilOpCodes.Ldc_I4_0);

        foreach (var field in Instance(type))
        {
            var held = field.Signature!.FieldType;
            code.Add(CilOpCodes.Ldc_I4, HashMultiplier);
            code.Add(CilOpCodes.Mul);
            if (IsNumbered(held) || IsFloating(held))
            {
                code.Add(CilOpCodes.Ldarg_0);
                code.Add(CilOpCodes.Ldfld, field);
                code.Add(CilOpCodes.Conv_I4);
                code.Add(CilOpCodes.Add);
                continue;
            }

            code.Add(CilOpCodes.Call, Member(held, "get_Default", MethodSignature.CreateStatic(Comparer(Opened()))));
            code.Add(CilOpCodes.Ldarg_0);
            code.Add(CilOpCodes.Ldfld, field);
            code.Add(CilOpCodes.Callvirt,
                Member(held, "GetHashCode", MethodSignature.CreateInstance(_corlib.Int32, [Opened()])));
            code.Add(CilOpCodes.Add);
        }

        code.Add(CilOpCodes.Ret);

        return body;
    }

    // The engine compares these bit for bit and the value works as a hash. Floating numbers differ because NaN equals
    // itself.
    private static bool IsNumbered(TypeSignature type)
    {
        return type is CorLibTypeSignature
        {
            ElementType: ElementType.Boolean or ElementType.Char or ElementType.I1 or ElementType.U1 or ElementType.I2
            or ElementType.U2 or ElementType.I4 or ElementType.U4 or ElementType.I8 or ElementType.U8
        };
    }

    // Floating numbers are equal by value or when both are NaN. The value cut to a whole number is a matching hash.
    private static bool IsFloating(TypeSignature type)
    {
        return type is CorLibTypeSignature { ElementType: ElementType.R4 or ElementType.R8 };
    }

    private static void EqualFloating(CilInstructionCollection code, FieldDefinition field, CilInstruction differ)
    {
        var equal = new CilInstruction(CilOpCodes.Nop);
        code.Add(CilOpCodes.Ldarg_0);
        code.Add(CilOpCodes.Ldfld, field);
        code.Add(CilOpCodes.Ldarg_1);
        code.Add(CilOpCodes.Ldfld, field);
        code.Add(CilOpCodes.Beq, new CilInstructionLabel(equal));
        foreach (var side in new[] { CilOpCodes.Ldarg_0, CilOpCodes.Ldarg_1 })
        {
            code.Add(side);
            code.Add(CilOpCodes.Ldfld, field);
            code.Add(side);
            code.Add(CilOpCodes.Ldfld, field);
            code.Add(CilOpCodes.Beq, new CilInstructionLabel(differ));
        }

        code.Add(equal);
    }

    private MemberReference Member(TypeSignature compared, string name, MethodSignature signature)
    {
        return new MemberReference(new TypeSpecification(Comparer(compared)), name, signature);
    }

    private GenericInstanceTypeSignature Comparer(TypeSignature compared)
    {
        return new GenericInstanceTypeSignature(_comparer, false, [compared]);
    }

    private static GenericParameterSignature Opened()
    {
        return new GenericParameterSignature(GenericParameterType.Type, 0);
    }

    private static IEnumerable<FieldDefinition> Instance(TypeDefinition type)
    {
        return type.Fields.Where(field => !field.IsStatic && field.Signature is not null);
    }

    private static TypeDefinition? OwnStruct(TypeSignature type)
    {
        return type is TypeDefOrRefSignature
        {
            Type: TypeDefinition { IsValueType: true, IsEnum: false, GenericParameters.Count: 0 } own
        }
            ? own
            : null;
    }

    private static bool IsEquatable(TypeDefinition type)
    {
        return type.Interfaces.Any(one => one.Interface is TypeSpecification
        {
            Signature: GenericInstanceTypeSignature { TypeArguments: [var argument] } generic
        } && generic.GenericType.IsTypeOf("System", "IEquatable`1") && OwnStruct(argument) == type);
    }

    private static MethodDefinition? TypedEquals(TypeDefinition type, TypeSignature self)
    {
        return type.Methods.FirstOrDefault(method => method is
               {
                   Name.Value: "Equals",
                   IsStatic: false,
                   Signature: { ReturnType: { } returned, ParameterTypes: [{ } parameter] }
               }
               && returned.IsTypeOf("System", "Boolean")
               && SignatureComparer.Default.Equals(parameter, self));
    }

    private static MethodDefinition? OwnEquals(TypeDefinition type)
    {
        return type.Methods.FirstOrDefault(method => method is
        {
            Name.Value: "Equals", IsStatic: false, IsVirtual: true, Signature.ParameterTypes: [{ } parameter]
        } && parameter.IsTypeOf("System", "Object"));
    }

    private static bool IsOwnHash(MethodDefinition method)
    {
        return method is
        {
            Name.Value: "GetHashCode", IsStatic: false, IsVirtual: true, Signature.ParameterTypes.Count: 0
        };
    }
}
