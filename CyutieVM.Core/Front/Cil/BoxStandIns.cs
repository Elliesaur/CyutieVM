using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using MethodAttributes = AsmResolver.PE.DotNet.Metadata.Tables.MethodAttributes;
using TypeAttributes = AsmResolver.PE.DotNet.Metadata.Tables.TypeAttributes;

namespace CyutieVM.Core.Front.Cil;

/// <summary>
///     Declares the classes the host uses for boxes of the program's values. The box stays in the engine and each
///     stand-in member runs there on it.
/// </summary>
internal static partial class BoxStandIns
{
    private const MethodAttributes InterfaceSlot = MethodAttributes.Final | MethodAttributes.NewSlot;

    /// <summary>
    ///     Returns the module's boxed enums and structs in module order. Only boxes in methods the engine runs count.
    /// </summary>
    public static IReadOnlyList<TypeDefinition> BoxedValues(
        ModuleDefinition module, IReadOnlySet<MethodDefinition> kept)
    {
        HashSet<TypeDefinition> boxed = new(ReferenceEqualityComparer.Instance);
        foreach (var method in module.GetAllTypes().SelectMany(type => type.Methods))
        {
            if (kept.Contains(method) || method.CilMethodBody is not { } body) continue;

            foreach (var instruction in body.Instructions)
                if (instruction is { OpCode.Code: CilCode.Box, Operand: TypeDefinition { IsValueType: true } own }
                    && own.GenericParameters.Count == 0
                    && ReferenceEquals(own.DeclaringModule, module))
                    boxed.Add(own);
        }

        return [.. module.GetAllTypes().Where(boxed.Contains)];
    }

    public static IReadOnlyDictionary<TypeDefinition, TypeDefinition> Declare(
        ModuleDefinition module, TypeDefinition owner, IReadOnlyList<TypeDefinition> values)
    {
        Dictionary<TypeDefinition, TypeDefinition> standIns = new(ReferenceEqualityComparer.Instance);
        foreach (var boxed in values)
        {
            var standIn = new TypeDefinition(null, $"{boxed.Name} box",
                TypeAttributes.NestedAssembly | TypeAttributes.Sealed | TypeAttributes.Class,
                module.CorLibTypeFactory.Object.Type);
            owner.NestedTypes.Add(standIn);

            if (boxed.IsEnum) StandForEnum(module, standIn, boxed);
            else StandForStruct(module, standIn, boxed);

            standIns[standIn] = boxed;
        }

        return standIns;
    }

    private static void StandForEnum(ModuleDefinition module, TypeDefinition standIn, TypeDefinition boxed)
    {
        var text = Text(module, boxed);
        standIn.Methods.Add(text);
        standIn.Methods.Add(Equality(module, boxed));
        standIn.Methods.Add(Hash(module, boxed));
        standIn.Interfaces.Add(new InterfaceImplementation(module.DefaultImporter.ImportType(typeof(IFormattable))));
        standIn.Methods.Add(Formatted(module, boxed, text));
    }

    // An enum without [Flags] gets its text from the lowering's selection of a member name by value.
    private static MethodDefinition Text(ModuleDefinition module, TypeDefinition boxed)
    {
        var corlib = module.CorLibTypeFactory;
        var (method, il) = Override("ToString", MethodSignature.CreateInstance(corlib.String));
        var type = boxed.ToTypeSignature(true);

        LoadBoxed(il, boxed);
        if (OwnEnumRewrite.IsFlags(boxed) && OwnEnumRewrite.TextOf(module, boxed) is { } flagsText)
        {
            il.Add(CilOpCodes.Call, flagsText);
        }
        else
        {
            var value = new CilLocalVariable(type);
            method.CilMethodBody!.LocalVariables.Add(value);
            il.Add(CilOpCodes.Stloc, value);
            il.Add(CilOpCodes.Ldloca, value);
            il.Add(CilOpCodes.Constrained, boxed);
            il.Add(CilOpCodes.Callvirt, module.DefaultImporter.ImportMethod(
                typeof(object).GetMethod(nameof(object.ToString), Type.EmptyTypes)!));
        }

        il.Add(CilOpCodes.Ret);
        return method;
    }

    private static MethodDefinition Equality(ModuleDefinition module, TypeDefinition boxed)
    {
        var corlib = module.CorLibTypeFactory;
        var (method, il) = Override("Equals", MethodSignature.CreateInstance(corlib.Boolean, [corlib.Object]));

        var unequal = new CilInstructionLabel();
        il.Add(CilOpCodes.Ldarg_1);
        il.Add(CilOpCodes.Isinst, boxed);
        il.Add(CilOpCodes.Brfalse, unequal);
        LoadBoxed(il, boxed);
        il.Add(CilOpCodes.Ldarg_1);
        il.Add(CilOpCodes.Unbox_Any, boxed);
        il.Add(CilOpCodes.Ceq);
        il.Add(CilOpCodes.Ret);
        unequal.Instruction = il.Add(CilOpCodes.Ldc_I4_0);
        il.Add(CilOpCodes.Ret);

        return method;
    }

    // The framework hashes an enum like its underlying number. An eight byte number combines its two halves.
    private static MethodDefinition Hash(ModuleDefinition module, TypeDefinition boxed)
    {
        var corlib = module.CorLibTypeFactory;
        var (method, il) = Override("GetHashCode", MethodSignature.CreateInstance(corlib.Int32));
        var underlying = boxed.GetEnumUnderlyingType()?.ElementType;

        LoadBoxed(il, boxed);
        if (underlying is ElementType.I8 or ElementType.U8)
        {
            var value = new CilLocalVariable(corlib.Int64);
            method.CilMethodBody!.LocalVariables.Add(value);
            il.Add(CilOpCodes.Stloc, value);
            il.Add(CilOpCodes.Ldloc, value);
            il.Add(CilOpCodes.Conv_I4);
            il.Add(CilOpCodes.Ldloc, value);
            il.Add(CilOpCodes.Ldc_I4, 32);
            il.Add(underlying == ElementType.U8 ? CilOpCodes.Shr_Un : CilOpCodes.Shr);
            il.Add(CilOpCodes.Conv_I4);
            il.Add(CilOpCodes.Xor);
        }
        else
        {
            il.Add(CilOpCodes.Conv_I4);
        }

        il.Add(CilOpCodes.Ret);
        return method;
    }

    // The general and empty formats write the name and the decimal format writes the number. Any other format throws
    // NotSupportedException.
    private static MethodDefinition Formatted(ModuleDefinition module, TypeDefinition boxed, MethodDefinition text)
    {
        var corlib = module.CorLibTypeFactory;
        var importer = module.DefaultImporter;
        var (method, il) = Override("ToString",
            MethodSignature.CreateInstance(corlib.String,
                [corlib.String, importer.ImportTypeSignature(typeof(IFormatProvider))]),
            InterfaceSlot);

        var equals = importer.ImportMethod(
            typeof(string).GetMethod("op_Equality", [typeof(string), typeof(string)])!);
        var named = new CilInstructionLabel();
        var numbered = new CilInstructionLabel();

        il.Add(CilOpCodes.Ldarg_1);
        il.Add(CilOpCodes.Brfalse, named);
        il.Add(CilOpCodes.Ldarg_1);
        il.Add(CilOpCodes.Callvirt,
            importer.ImportMethod(typeof(string).GetProperty(nameof(string.Length))!.GetMethod!));
        il.Add(CilOpCodes.Brfalse, named);
        foreach (var (format, target) in new[] { ("G", named), ("g", named), ("D", numbered), ("d", numbered) })
        {
            il.Add(CilOpCodes.Ldarg_1);
            il.Add(CilOpCodes.Ldstr, format);
            il.Add(CilOpCodes.Call, equals);
            il.Add(CilOpCodes.Brtrue, target);
        }

        il.Add(CilOpCodes.Ldstr, "This enum format is not supported for a value the program boxed.");
        il.Add(CilOpCodes.Newobj,
            importer.ImportMethod(typeof(NotSupportedException).GetConstructor([typeof(string)])!));
        il.Add(CilOpCodes.Throw);

        named.Instruction = il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Call, text);
        il.Add(CilOpCodes.Ret);

        numbered.Instruction = il.Add(CilOpCodes.Nop);
        WriteNumber(module, method, boxed);

        return method;
    }

    private static void WriteNumber(ModuleDefinition module, MethodDefinition method, TypeDefinition boxed)
    {
        var underlying = boxed.GetEnumUnderlyingType()
                         ?? throw new InvalidOperationException($"'{boxed.FullName}' has no underlying type.");
        var number = new CilLocalVariable(underlying);
        method.CilMethodBody!.LocalVariables.Add(number);

        var il = method.CilMethodBody.Instructions;
        LoadBoxed(il, boxed);
        il.Add(CilOpCodes.Stloc, number);
        il.Add(CilOpCodes.Ldloca, number);
        il.Add(CilOpCodes.Call, new MemberReference(underlying.ToTypeDefOrRef(), "ToString",
            MethodSignature.CreateInstance(module.CorLibTypeFactory.String)));
        il.Add(CilOpCodes.Ret);
    }

    private static void LoadBoxed(CilInstructionCollection il, TypeDefinition boxed)
    {
        il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Unbox_Any, boxed);
    }

    private static (MethodDefinition Method, CilInstructionCollection Il) Override(
        string name, MethodSignature signature, MethodAttributes slot = MethodAttributes.ReuseSlot)
    {
        var method = new MethodDefinition(name,
            MethodAttributes.Public | MethodAttributes.Virtual | MethodAttributes.HideBySig | slot, signature);
        method.Parameters.PullUpdatesFromMethodSignature();
        method.CilMethodBody = new CilMethodBody();

        return (method, method.CilMethodBody.Instructions);
    }
}
