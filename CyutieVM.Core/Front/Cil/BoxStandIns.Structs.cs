using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Front.Metadata.Extensions;
using MethodAttributes = AsmResolver.PE.DotNet.Metadata.Tables.MethodAttributes;

namespace CyutieVM.Core.Front.Cil;

// Stand-ins for boxes of the program's structs run declared members on the box. Undeclared equality and hashing use the
// fields if all are numbers and throw NotSupportedException otherwise. Undeclared text is the stand-in's type name.
internal static partial class BoxStandIns
{
    private static void StandForStruct(ModuleDefinition module, TypeDefinition standIn, TypeDefinition boxed)
    {
        var corlib = module.CorLibTypeFactory;
        var numbers = NumberFields(boxed);

        if (Declared(boxed, "ToString", []) is { } text)
            standIn.Methods.Add(Forwarding(boxed, text, "ToString"));

        if (Declared(boxed, "Equals", [corlib.Object]) is { } equals)
            standIn.Methods.Add(Forwarding(boxed, equals, "Equals"));
        else
            standIn.Methods.Add(numbers is null ? Refusing(module, "Equals", [corlib.Object], corlib.Boolean)
                : FieldEquality(module, boxed, numbers));

        if (Declared(boxed, "GetHashCode", []) is { } hash)
            standIn.Methods.Add(Forwarding(boxed, hash, "GetHashCode"));
        else
            standIn.Methods.Add(numbers is null ? Refusing(module, "GetHashCode", [], corlib.Int32)
                : FieldHash(module, boxed, numbers));

        var formatProvider = module.DefaultImporter.ImportTypeSignature(typeof(IFormatProvider));
        if (Declared(boxed, "ToString", [corlib.String, formatProvider]) is { } formatted)
        {
            var formattable = module.DefaultImporter.ImportType(typeof(IFormattable));
            standIn.Interfaces.Add(new InterfaceImplementation(formattable));
            standIn.Methods.Add(Forwarding(boxed, formatted, "ToString", InterfaceSlot));
        }
    }

    private static MethodDefinition? Declared(TypeDefinition boxed, string name, TypeSignature[] parameters)
    {
        return boxed.Methods.FirstOrDefault(method =>
            method is { IsStatic: false, IsVirtual: true }
            && method.Name == name
            && method.Signature is { } signature
            && signature.ParameterTypes.SequenceEqual(parameters, SignatureComparer.Default));
    }

    // The member is called on a copy of the box like a framework call on a box.
    private static MethodDefinition Forwarding(
        TypeDefinition boxed, MethodDefinition member, string name, MethodAttributes slot = MethodAttributes.ReuseSlot)
    {
        var signature = member.Signature!;
        var (method, il) = Override(
            name, MethodSignature.CreateInstance(signature.ReturnType, signature.ParameterTypes), slot);
        var copy = new CilLocalVariable(boxed.ToTypeSignature(true));
        method.CilMethodBody!.LocalVariables.Add(copy);

        LoadBoxed(il, boxed);
        il.Add(CilOpCodes.Stloc, copy);
        il.Add(CilOpCodes.Ldloca, copy);
        foreach (var parameter in method.Parameters) il.Add(CilOpCodes.Ldarg, parameter);
        il.Add(CilOpCodes.Call, member);
        il.Add(CilOpCodes.Ret);

        return method;
    }

    private static MethodDefinition Refusing(
        ModuleDefinition module, string name, TypeSignature[] parameters, TypeSignature returned)
    {
        var (method, il) = Override(name, MethodSignature.CreateInstance(returned, parameters));
        il.Add(CilOpCodes.Ldstr, $"{name} is not supported on a struct the program boxed with a field that is not a "
                                  + "number.");
        il.Add(CilOpCodes.Newobj, module.DefaultImporter.ImportMethod(
            typeof(NotSupportedException).GetConstructor([typeof(string)])!));
        il.Add(CilOpCodes.Throw);

        return method;
    }

    private static MethodDefinition FieldEquality(
        ModuleDefinition module, TypeDefinition boxed, IReadOnlyList<FieldDefinition> fields)
    {
        var corlib = module.CorLibTypeFactory;
        var (method, il) = Override("Equals", MethodSignature.CreateInstance(corlib.Boolean, [corlib.Object]));
        var mine = new CilLocalVariable(boxed.ToTypeSignature(true));
        var theirs = new CilLocalVariable(boxed.ToTypeSignature(true));
        method.CilMethodBody!.LocalVariables.Add(mine);
        method.CilMethodBody.LocalVariables.Add(theirs);

        var unequal = new CilInstructionLabel();
        il.Add(CilOpCodes.Ldarg_1);
        il.Add(CilOpCodes.Isinst, boxed);
        il.Add(CilOpCodes.Brfalse, unequal);
        LoadBoxed(il, boxed);
        il.Add(CilOpCodes.Stloc, mine);
        il.Add(CilOpCodes.Ldarg_1);
        il.Add(CilOpCodes.Unbox_Any, boxed);
        il.Add(CilOpCodes.Stloc, theirs);

        // Floating fields compare like the framework's Equals and treat two NaNs as equal.
        foreach (var field in fields)
        {
            if (IsFloating(field))
            {
                var same = new CilInstructionLabel();
                il.Add(CilOpCodes.Ldloc, mine);
                il.Add(CilOpCodes.Ldfld, field);
                il.Add(CilOpCodes.Ldloc, theirs);
                il.Add(CilOpCodes.Ldfld, field);
                il.Add(CilOpCodes.Beq, same);
                il.Add(CilOpCodes.Ldloc, mine);
                il.Add(CilOpCodes.Ldfld, field);
                il.Add(CilOpCodes.Dup);
                il.Add(CilOpCodes.Beq, unequal);
                il.Add(CilOpCodes.Ldloc, theirs);
                il.Add(CilOpCodes.Ldfld, field);
                il.Add(CilOpCodes.Dup);
                il.Add(CilOpCodes.Beq, unequal);
                same.Instruction = il.Add(CilOpCodes.Nop);
            }
            else
            {
                il.Add(CilOpCodes.Ldloc, mine);
                il.Add(CilOpCodes.Ldfld, field);
                il.Add(CilOpCodes.Ldloc, theirs);
                il.Add(CilOpCodes.Ldfld, field);
                il.Add(CilOpCodes.Bne_Un, unequal);
            }
        }

        il.Add(CilOpCodes.Ldc_I4_1);
        il.Add(CilOpCodes.Ret);
        unequal.Instruction = il.Add(CilOpCodes.Ldc_I4_0);
        il.Add(CilOpCodes.Ret);

        return method;
    }

    // Floating fields add nothing to the hash because equal values such as two NaNs or both zeros can differ in their
    // bits.
    private static MethodDefinition FieldHash(
        ModuleDefinition module, TypeDefinition boxed, IReadOnlyList<FieldDefinition> fields)
    {
        var corlib = module.CorLibTypeFactory;
        var (method, il) = Override("GetHashCode", MethodSignature.CreateInstance(corlib.Int32));
        var mine = new CilLocalVariable(boxed.ToTypeSignature(true));
        method.CilMethodBody!.LocalVariables.Add(mine);

        LoadBoxed(il, boxed);
        il.Add(CilOpCodes.Stloc, mine);
        il.Add(CilOpCodes.Ldc_I4_0);
        foreach (var field in fields.Where(field => !IsFloating(field)))
        {
            il.Add(CilOpCodes.Ldc_I4, 31);
            il.Add(CilOpCodes.Mul);
            il.Add(CilOpCodes.Ldloc, mine);
            il.Add(CilOpCodes.Ldfld, field);
            il.Add(CilOpCodes.Conv_I4);
            il.Add(CilOpCodes.Xor);
        }

        il.Add(CilOpCodes.Ret);
        return method;
    }

    // The instance fields of a struct whose every field is a number, a flag, a character or an enum.
    private static IReadOnlyList<FieldDefinition>? NumberFields(TypeDefinition boxed)
    {
        List<FieldDefinition> fields = [.. boxed.Fields.Where(field => !field.IsStatic)];

        return fields.All(field => Scalar(field) is not null) ? fields : null;
    }

    // An enum counts as its underlying type.
    private static CorLibTypeSignature? Scalar(FieldDefinition field)
    {
        var type = field.Signature?.FieldType;
        if (type is TypeDefOrRefSignature { Type: var named }
            && named.EnumUnderlyingType() is CorLibTypeSignature inner)
            return inner;

        return type is CorLibTypeSignature
        {
            ElementType: ElementType.Boolean or ElementType.Char or ElementType.I1 or ElementType.U1
            or ElementType.I2 or ElementType.U2 or ElementType.I4 or ElementType.U4 or ElementType.I8
            or ElementType.U8 or ElementType.R4 or ElementType.R8
        } scalar
            ? scalar
            : null;
    }

    private static bool IsFloating(FieldDefinition field)
    {
        return Scalar(field) is { ElementType: ElementType.R4 or ElementType.R8 };
    }
}
