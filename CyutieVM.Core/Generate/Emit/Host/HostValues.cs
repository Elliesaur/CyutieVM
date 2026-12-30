using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;

namespace CyutieVM.Core.Generate.Emit.Host;

/// <summary>Makes a host object containing the value of one number and reads one back.</summary>
internal sealed class HostValues
{
    private const int Kinds = 19;

    private HostValues(MethodDefinition into, MethodDefinition outOf)
    {
        Into = into;
        OutOf = outOf;
    }

    /// <summary>Gets the member that creates the object a number represents on the type it receives.</summary>
    public MethodDefinition Into { get; }

    /// <summary>Gets the member that reads the number a host object holds back into a value.</summary>
    public MethodDefinition OutOf { get; }

    public static HostValues DeclaredIn(IlTarget target, HostHandles handles)
    {
        var module = target.Holder.DeclaringModule
            ?? throw new EmissionException("This target's holder belongs to no module.");

        var corlib = module.CorLibTypeFactory;
        var reflected = module.DefaultImporter.ImportTypeSignature(typeof(Type));
        var into = new MethodDefinition(
            target.NextName(),
            EngineAccess.Member,
            MethodSignature.CreateStatic(corlib.Object, [corlib.Int64, reflected]));

        var outOf = new MethodDefinition(
            target.NextName(),
            EngineAccess.Member,
            MethodSignature.CreateStatic(corlib.Int64, [corlib.Object, reflected]));

        target.Holder.Methods.Add(into);
        target.Holder.Methods.Add(outOf);

        WriteMaking(module, into, handles, reflected);
        WriteReading(module, outOf, reflected);

        return new HostValues(into, outOf);
    }

    private static void WriteMaking(
        ModuleDefinition module, MethodDefinition into, HostHandles handles, TypeSignature reflected)
    {
        var body = StartBody(into, reflected, out var declared);
        var il = body.Instructions;
        var corlib = module.CorLibTypeFactory;
        var importer = module.DefaultImporter;
        var held = new CilInstructionLabel();
        var numbered = new CilInstructionLabel();
        var arms = Arms();

        Underneath(il, importer, declared);
        il.Add(CilOpCodes.Ldloc, declared);
        il.Add(CilOpCodes.Callvirt, Enumerated(importer));
        il.Add(CilOpCodes.Brfalse, numbered);
        il.Add(CilOpCodes.Ldloc, declared);
        il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Call, Objecting(importer));
        il.Add(CilOpCodes.Ret);

        numbered.Instruction = il.Add(CilOpCodes.Nop);
        Natural(il, importer, declared, true);
        il.Add(CilOpCodes.Ldloc, declared);
        il.Add(CilOpCodes.Call, Counted(importer));
        il.Add(CilOpCodes.Switch, Labels(arms, held));
        il.Add(CilOpCodes.Br, held);

        Arm(il, arms, TypeCode.Boolean);
        il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Ldc_I4_0);
        il.Add(CilOpCodes.Conv_I8);
        il.Add(CilOpCodes.Cgt_Un);
        Boxes(il, importer, corlib.Boolean);

        Narrowed(il, importer, arms, TypeCode.Char, CilOpCodes.Conv_U2, corlib.Char);
        Narrowed(il, importer, arms, TypeCode.SByte, CilOpCodes.Conv_I1, corlib.SByte);
        Narrowed(il, importer, arms, TypeCode.Byte, CilOpCodes.Conv_U1, corlib.Byte);
        Narrowed(il, importer, arms, TypeCode.Int16, CilOpCodes.Conv_I2, corlib.Int16);
        Narrowed(il, importer, arms, TypeCode.UInt16, CilOpCodes.Conv_U2, corlib.UInt16);
        Narrowed(il, importer, arms, TypeCode.Int32, CilOpCodes.Conv_I4, corlib.Int32);
        Narrowed(il, importer, arms, TypeCode.UInt32, CilOpCodes.Conv_U4, corlib.UInt32);
        Narrowed(il, importer, arms, TypeCode.Int64, null, corlib.Int64);
        Narrowed(il, importer, arms, TypeCode.UInt64, null, corlib.UInt64);

        Arm(il, arms, TypeCode.Single);
        il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Call, Bits(importer, false));
        il.Add(CilOpCodes.Conv_R4);
        Boxes(il, importer, corlib.Single);

        Arm(il, arms, TypeCode.Double);
        il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Call, Bits(importer, false));
        Boxes(il, importer, corlib.Double);

        held.Instruction = il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Call, handles.Resolves);
        il.Add(CilOpCodes.Ret);
        il.OptimizeMacros();
    }

    private static void WriteReading(
        ModuleDefinition module, MethodDefinition outOf, TypeSignature reflected)
    {
        var body = StartBody(outOf, reflected, out var declared);
        var il = body.Instructions;
        var corlib = module.CorLibTypeFactory;
        var importer = module.DefaultImporter;
        var refused = new CilInstructionLabel();
        var nothing = new CilInstructionLabel();
        var numbered = new CilInstructionLabel();
        var arms = Arms();

        il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Brfalse, nothing);
        Underneath(il, importer, declared);
        il.Add(CilOpCodes.Ldloc, declared);
        il.Add(CilOpCodes.Callvirt, Enumerated(importer));
        il.Add(CilOpCodes.Brfalse, numbered);
        il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Call, Widening(importer));
        il.Add(CilOpCodes.Ret);

        numbered.Instruction = il.Add(CilOpCodes.Nop);
        Natural(il, importer, declared, false);
        il.Add(CilOpCodes.Ldloc, declared);
        il.Add(CilOpCodes.Call, Counted(importer));
        il.Add(CilOpCodes.Switch, Labels(arms, refused));
        il.Add(CilOpCodes.Br, refused);

        Widened(il, importer, arms, TypeCode.Boolean, corlib.Boolean, true);
        Widened(il, importer, arms, TypeCode.Char, corlib.Char, false);
        Widened(il, importer, arms, TypeCode.SByte, corlib.SByte, true);
        Widened(il, importer, arms, TypeCode.Byte, corlib.Byte, false);
        Widened(il, importer, arms, TypeCode.Int16, corlib.Int16, true);
        Widened(il, importer, arms, TypeCode.UInt16, corlib.UInt16, false);
        Widened(il, importer, arms, TypeCode.Int32, corlib.Int32, true);
        Widened(il, importer, arms, TypeCode.UInt32, corlib.UInt32, false);
        Widened(il, importer, arms, TypeCode.Int64, corlib.Int64, true);
        Widened(il, importer, arms, TypeCode.UInt64, corlib.UInt64, false);

        Arm(il, arms, TypeCode.Single);
        Unboxes(il, importer, corlib.Single);
        il.Add(CilOpCodes.Conv_R8);
        il.Add(CilOpCodes.Call, Bits(importer, true));
        il.Add(CilOpCodes.Ret);

        Arm(il, arms, TypeCode.Double);
        Unboxes(il, importer, corlib.Double);
        il.Add(CilOpCodes.Call, Bits(importer, true));
        il.Add(CilOpCodes.Ret);

        nothing.Instruction = il.Add(CilOpCodes.Ldc_I4_0);
        il.Add(CilOpCodes.Conv_I8);
        il.Add(CilOpCodes.Ret);

        refused.Instruction = il.Add(CilOpCodes.Ldnull);
        il.Add(CilOpCodes.Throw);
        il.OptimizeMacros();
    }

    private static CilMethodBody StartBody(
        MethodDefinition member, TypeSignature reflected, out CilLocalVariable declared)
    {
        var body = new CilMethodBody();
        body.InitializeLocals = true;
        member.CilMethodBody = body;
        declared = new CilLocalVariable(reflected);
        body.LocalVariables.Add(declared);

        return body;
    }

    private static void Underneath(
        CilInstructionCollection il, ReferenceImporter importer, CilLocalVariable declared)
    {
        var wraps = new CilInstructionLabel();
        il.Add(CilOpCodes.Ldarg_1);
        il.Add(CilOpCodes.Call, Wrapped(importer));
        il.Add(CilOpCodes.Stloc, declared);
        il.Add(CilOpCodes.Ldloc, declared);
        il.Add(CilOpCodes.Brtrue, wraps);
        il.Add(CilOpCodes.Ldarg_1);
        il.Add(CilOpCodes.Stloc, declared);
        wraps.Instruction = il.Add(CilOpCodes.Nop);
    }

    private static void Natural(
        CilInstructionCollection il, ReferenceImporter importer, CilLocalVariable declared, bool making)
    {
        Type[] natural = [typeof(nint), typeof(nuint)];
        foreach (var number in natural)
        {
            var signed = number == typeof(nint);
            var next = new CilInstructionLabel();
            il.Add(CilOpCodes.Ldloc, declared);
            HostTypes.WriteType(il, importer, importer.ImportType(number));
            il.Add(CilOpCodes.Bne_Un, next);
            il.Add(CilOpCodes.Ldarg_0);

            if (making)
            {
                il.Add(signed ? CilOpCodes.Conv_I : CilOpCodes.Conv_U);
                il.Add(CilOpCodes.Box, importer.ImportType(number));
            }
            else
            {
                il.Add(CilOpCodes.Unbox_Any, importer.ImportType(number));
                il.Add(signed ? CilOpCodes.Conv_I8 : CilOpCodes.Conv_U8);
            }

            il.Add(CilOpCodes.Ret);
            next.Instruction = il.Add(CilOpCodes.Nop);
        }
    }

    private static void Narrowed(
        CilInstructionCollection il,
        ReferenceImporter importer,
        IReadOnlyList<CilInstructionLabel> arms,
        TypeCode kind,
        CilOpCode? narrows,
        TypeSignature number)
    {
        Arm(il, arms, kind);
        il.Add(CilOpCodes.Ldarg_0);
        if (narrows is { } narrowing) il.Add(narrowing);

        Boxes(il, importer, number);
    }

    private static void Widened(
        CilInstructionCollection il,
        ReferenceImporter importer,
        IReadOnlyList<CilInstructionLabel> arms,
        TypeCode kind,
        TypeSignature number,
        bool signed)
    {
        Arm(il, arms, kind);
        Unboxes(il, importer, number);
        il.Add(signed ? CilOpCodes.Conv_I8 : CilOpCodes.Conv_U8);
        il.Add(CilOpCodes.Ret);
    }

    private static void Arm(
        CilInstructionCollection il, IReadOnlyList<CilInstructionLabel> arms, TypeCode kind)
    {
        arms[(int)kind].Instruction = il.Add(CilOpCodes.Nop);
    }

    private static void Boxes(
        CilInstructionCollection il, ReferenceImporter importer, TypeSignature number)
    {
        il.Add(CilOpCodes.Box, importer.ImportType(number.ToTypeDefOrRef()));
        il.Add(CilOpCodes.Ret);
    }

    private static void Unboxes(
        CilInstructionCollection il, ReferenceImporter importer, TypeSignature number)
    {
        il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Unbox_Any, importer.ImportType(number.ToTypeDefOrRef()));
    }

    private static List<CilInstructionLabel> Arms()
    {
        List<CilInstructionLabel> arms = [];
        for (var at = 0; at < Kinds; at++) arms.Add(new CilInstructionLabel());

        return arms;
    }

    private static List<ICilLabel> Labels(
        IReadOnlyList<CilInstructionLabel> arms, CilInstructionLabel otherwise)
    {
        TypeCode[] named =
        [
            TypeCode.Boolean, TypeCode.Char, TypeCode.SByte, TypeCode.Byte, TypeCode.Int16, TypeCode.UInt16,
            TypeCode.Int32, TypeCode.UInt32, TypeCode.Int64, TypeCode.UInt64, TypeCode.Single, TypeCode.Double
        ];

        HashSet<int> numbers = [.. named.Select(kind => (int)kind)];
        List<ICilLabel> labels = [];
        for (var at = 0; at < arms.Count; at++) labels.Add(numbers.Contains(at) ? arms[at] : otherwise);

        return labels;
    }

    private static IMethodDescriptor Wrapped(ReferenceImporter importer)
    {
        return importer.ImportMethod(
            typeof(Nullable).GetMethod(nameof(Nullable.GetUnderlyingType), [typeof(Type)])
            ?? throw new EmissionException("The host has no reading of the type a nullable one wraps."));
    }

    private static IMethodDescriptor Enumerated(ReferenceImporter importer)
    {
        return importer.ImportMethod(
            typeof(Type).GetProperty(nameof(Type.IsEnum))?.GetGetMethod()
            ?? throw new EmissionException("The host has no result to whether a type is an enumeration."));
    }

    private static IMethodDescriptor Objecting(ReferenceImporter importer)
    {
        return importer.ImportMethod(
            typeof(Enum).GetMethod(nameof(Enum.ToObject), [typeof(Type), typeof(long)])
            ?? throw new EmissionException(
                "The host has no making of one enumeration's value out of a number."));
    }

    private static IMethodDescriptor Counted(ReferenceImporter importer)
    {
        return importer.ImportMethod(
            typeof(Type).GetMethod(nameof(Type.GetTypeCode), [typeof(Type)])
            ?? throw new EmissionException("The host has no kind of a type."));
    }

    private static IMethodDescriptor Widening(ReferenceImporter importer)
    {
        return importer.ImportMethod(
            typeof(Convert).GetMethod(nameof(Convert.ToInt64), [typeof(object)])
            ?? throw new EmissionException("The host has no widening of a value to a whole number."));
    }

    private static IMethodDescriptor Bits(ReferenceImporter importer, bool outward)
    {
        return importer.ImportMethod(
            (outward
                ? typeof(BitConverter).GetMethod(nameof(BitConverter.DoubleToInt64Bits), [typeof(double)])
                : typeof(BitConverter).GetMethod(nameof(BitConverter.Int64BitsToDouble), [typeof(long)]))
            ?? throw new EmissionException("The host has no reading of a value as a double."));
    }
}
