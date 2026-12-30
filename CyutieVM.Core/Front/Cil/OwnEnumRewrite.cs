using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Front.Cil.Patterns;
using CyutieVM.Core.Front.Rewriting;

namespace CyutieVM.Core.Front.Cil;

/// <summary>
///     Replaces framework enum members on program enums with program routines because the host cannot read their boxes.
///     <c>[Flags]</c> text and flag tests follow the framework's rules.
/// </summary>
internal sealed partial class OwnEnumRewrite : IInputRewrite
{
    private const string HolderName = "OwnEnums";

    private const string TextPrefix = "TextOf";

    private readonly Dictionary<TypeDefinition, MethodDefinition> _tests = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<(TypeDefinition, bool), MethodDefinition> _comparisons = [];

    public void Apply(RewriteContext context)
    {
        var module = context.Module;
        foreach (var body in module.GetAllTypes().SelectMany(type => type.Methods).ToList()
                     .Select(method => method.CilMethodBody).OfType<CilMethodBody>())
        {
            RewriteFlagTests(module, body);
            RewriteComparisons(module, body);
            RewriteSequenceTexts(module, body);

            var code = body.Instructions;
            for (var at = 0; at + 1 < code.Count; at++)
            {
                if (!IsObjectText(code[at + 1])
                    || code[at] is not
                    {
                        OpCode.Code: CilCode.Constrained or CilCode.Box, Operand: TypeDefinition flags
                    }
                    || !IsFlags(flags)
                    || TextOf(module, flags) is not { } routine)
                    continue;

                // A constrained call takes the address and the value has to be loaded from it.
                if (code[at].OpCode.Code == CilCode.Constrained) code[at].ReplaceWith(CilOpCodes.Ldobj, flags);
                else code[at].ReplaceWith(CilOpCodes.Nop);

                code[at + 1].ReplaceWith(CilOpCodes.Call, routine);
            }
        }
    }

    /// <summary>
    ///     Gets the routine that writes a <c>[Flags]</c> enum as the framework does or <c>null</c> if its members
    ///     cannot be read.
    /// </summary>
    public static MethodDefinition? TextOf(ModuleDefinition module, TypeDefinition flags)
    {
        var written = Holder(module).Methods.FirstOrDefault(method =>
            method.Name?.Value.StartsWith(TextPrefix, StringComparison.Ordinal) == true
            && method.Signature?.ParameterTypes is [TypeDefOrRefSignature { Type: var read }]
            && ReferenceEquals(read, flags));
        if (written is not null) return written;

        if (flags.Fields.FirstOrDefault(field => !field.IsStatic)?.Signature?.FieldType is not CorLibTypeSignature
            {
                ElementType: ElementType.I1 or ElementType.U1 or ElementType.I2 or ElementType.U2 or ElementType.I4
                or ElementType.U4 or ElementType.I8 or ElementType.U8
            } underlying)
            return null;

        List<(ulong Value, string Name)> members = [];
        var mask = Mask(underlying.ElementType);
        foreach (var field in flags.Fields.Where(field => field.IsStatic && field.Name is not null))
        {
            if (field.Constant?.Value?.Data is not { } data) return null;

            members.Add((Read(data) & mask, field.Name!.ToString()));
        }

        // The framework orders the members by unsigned value and walks them from the greatest down.
        members.Sort((left, right) => left.Value.CompareTo(right.Value));

        return Write(module, flags, underlying, mask, members);
    }

    public static bool IsFlags(TypeDefinition type)
    {
        return type.IsEnum && type.CustomAttributes.Any(attribute =>
            attribute.Constructor?.DeclaringType?.IsTypeOf("System", "FlagsAttribute") == true);
    }

    // `value.HasFlag(flag)` boxes both values and only the test reads the boxes.
    private void RewriteFlagTests(ModuleDefinition module, CilMethodBody body)
    {
        if (!body.Instructions.Any(IsFlagTest)) return;

        var stack = LiftedBody.Of(body).Stack;
        foreach (var test in body.Instructions.Where(IsFlagTest).ToList())
        {
            if (stack.Find(test, 1) is not
                {
                    OpCode.Code: CilCode.Box, Operand: TypeDefinition { IsEnum: true } own
                } value
                || stack.Find(test, 0) is not { OpCode.Code: CilCode.Box, Operand: TypeDefinition flagged } flag
                || !ReferenceEquals(own, flagged)
                || stack.Consumers(value) is not [_]
                || stack.Consumers(flag) is not [_])
                continue;

            value.ReplaceWith(CilOpCodes.Nop);
            flag.ReplaceWith(CilOpCodes.Nop);
            test.ReplaceWith(CilOpCodes.Call, FlagTest(module, own));
        }
    }

    // `value.CompareTo(other)` boxes the other value and either boxes the value or takes its address for a constrained
    // call.
    private void RewriteComparisons(ModuleDefinition module, CilMethodBody body)
    {
        if (!body.Instructions.Any(IsComparison)) return;

        var stack = LiftedBody.Of(body).Stack;
        foreach (var comparison in body.Instructions.Where(IsComparison).ToList())
        {
            var at = body.Instructions.IndexOf(comparison);
            var constrained = at > 0 && body.Instructions[at - 1].OpCode.Code == CilCode.Constrained
                ? body.Instructions[at - 1]
                : null;
            if (SoleBox(stack, comparison, 0) is not { Operand: TypeDefinition { IsEnum: true } own } other) continue;

            var value = constrained is null ? SoleBox(stack, comparison, 1) : null;
            if (!ReferenceEquals((constrained ?? value)?.Operand, own)) continue;

            if (Comparison(module, own, constrained is not null) is not { } routine) continue;

            other.ReplaceWith(CilOpCodes.Nop);
            value?.ReplaceWith(CilOpCodes.Nop);
            constrained?.ReplaceWith(CilOpCodes.Nop);
            comparison.ReplaceWith(CilOpCodes.Call, routine);
        }
    }

    private static CilInstruction? SoleBox(StackProducers stack, CilInstruction call, int depth)
    {
        return stack.Find(call, depth) is { OpCode.Code: CilCode.Box } box && stack.Consumers(box) is [_] ? box : null;
    }

    private static bool IsComparison(CilInstruction instruction)
    {
        return instruction is
               {
                   OpCode.Code: CilCode.Call or CilCode.Callvirt,
                   Operand: IMethodDescriptor { Name.Value: "CompareTo", Signature.ParameterTypes.Count: 1 } called
               }
               && called.DeclaringType?.IsTypeOf("System", "Enum") == true;
    }

    // Compares enums as the framework does. Types under 32 bits return the difference and others return -1, 0 or 1.
    private MethodDefinition? Comparison(ModuleDefinition module, TypeDefinition own, bool byAddress)
    {
        if (_comparisons.TryGetValue((own, byAddress), out var made)) return made;

        if (own.Fields.FirstOrDefault(field => !field.IsStatic)?.Signature?.FieldType is not CorLibTypeSignature
            {
                ElementType: ElementType.I1 or ElementType.U1 or ElementType.I2 or ElementType.U2 or ElementType.I4
                or ElementType.U4 or ElementType.I8 or ElementType.U8
            } underlying)
            return null;

        var unsigned = underlying.ElementType is ElementType.U1 or ElementType.U2 or ElementType.U4 or ElementType.U8;
        var enumType = own.ToTypeSignature(true);
        made = new MethodDefinition($"Compare{own.Name}",
            MethodAttributes.Assembly | MethodAttributes.Static | MethodAttributes.HideBySig,
            MethodSignature.CreateStatic(module.CorLibTypeFactory.Int32,
                [byAddress ? enumType.MakeByReferenceType() : enumType, enumType]));
        var body = new CilMethodBody();
        made.CilMethodBody = body;
        var il = body.Instructions;
        if (underlying.ElementType is ElementType.I1 or ElementType.U1 or ElementType.I2 or ElementType.U2)
        {
            il.Add(CilOpCodes.Ldarg_0);
            if (byAddress) il.Add(CilOpCodes.Ldobj, own);
            il.Add(CilOpCodes.Ldarg_1);
        }
        else
        {
            foreach (var greater in new[] { true, false })
            {
                il.Add(CilOpCodes.Ldarg_0);
                if (byAddress) il.Add(CilOpCodes.Ldobj, own);
                il.Add(CilOpCodes.Ldarg_1);
                il.Add(greater
                    ? unsigned ? CilOpCodes.Cgt_Un : CilOpCodes.Cgt
                    : unsigned ? CilOpCodes.Clt_Un : CilOpCodes.Clt);
            }
        }

        il.Add(CilOpCodes.Sub);
        il.Add(CilOpCodes.Ret);

        Holder(module).Methods.Add(made);
        _comparisons[(own, byAddress)] = made;

        return made;
    }

    private static bool IsFlagTest(CilInstruction instruction)
    {
        return instruction is
               {
                   OpCode.Code: CilCode.Call or CilCode.Callvirt,
                   Operand: IMethodDescriptor { Name.Value: "HasFlag" } called
               }
               && called.DeclaringType?.IsTypeOf("System", "Enum") == true;
    }

    private MethodDefinition FlagTest(ModuleDefinition module, TypeDefinition own)
    {
        if (_tests.TryGetValue(own, out var made)) return made;

        var enumType = own.ToTypeSignature(true);
        made = new MethodDefinition($"Has{own.Name}",
            MethodAttributes.Assembly | MethodAttributes.Static | MethodAttributes.HideBySig,
            MethodSignature.CreateStatic(module.CorLibTypeFactory.Boolean, [enumType, enumType]));
        var body = new CilMethodBody();
        made.CilMethodBody = body;
        var il = body.Instructions;
        il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Ldarg_1);
        il.Add(CilOpCodes.And);
        il.Add(CilOpCodes.Ldarg_1);
        il.Add(CilOpCodes.Ceq);
        il.Add(CilOpCodes.Ret);

        Holder(module).Methods.Add(made);
        _tests[own] = made;

        return made;
    }

    private static bool IsObjectText(CilInstruction instruction)
    {
        return instruction is
               {
                   OpCode.Code: CilCode.Callvirt, Operand: IMethodDescriptor { Name.Value: "ToString" } called
               }
               && called.DeclaringType?.IsTypeOf("System", "Object") == true
               && called.Signature is { ParameterTypes.Count: 0 };
    }

    private static MethodDefinition Write(
        ModuleDefinition module, TypeDefinition flags, CorLibTypeSignature underlying, ulong mask,
        List<(ulong Value, string Name)> members)
    {
        var corlib = module.CorLibTypeFactory;
        var importer = module.DefaultImporter;
        var routine = new MethodDefinition($"{TextPrefix}{flags.Name}",
            MethodAttributes.Assembly | MethodAttributes.Static | MethodAttributes.HideBySig,
            MethodSignature.CreateStatic(corlib.String, [flags.ToTypeSignature(true)]));
        var body = new CilMethodBody { InitializeLocals = true };
        routine.CilMethodBody = body;
        var rest = new CilLocalVariable(corlib.UInt64);
        var text = new CilLocalVariable(corlib.String);
        var number = new CilLocalVariable(underlying);
        body.LocalVariables.Add(rest);
        body.LocalVariables.Add(text);
        body.LocalVariables.Add(number);

        var il = body.Instructions;
        il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Conv_U8);
        il.Add(CilOpCodes.Ldc_I8, unchecked((long)mask));
        il.Add(CilOpCodes.And);
        il.Add(CilOpCodes.Stloc, rest);

        // A value with no bits set is written as the zero member or as 0.
        var set = new CilInstructionLabel();
        il.Add(CilOpCodes.Ldloc, rest);
        il.Add(CilOpCodes.Brtrue, set);
        il.Add(CilOpCodes.Ldstr, members is [(0, var none), ..] ? none : "0");
        il.Add(CilOpCodes.Ret);
        set.Instruction = il.Add(CilOpCodes.Nop);

        var descending = members.Where(member => member.Value != 0).Reverse().ToList();
        foreach (var (value, name) in descending)
        {
            var other = new CilInstructionLabel();
            il.Add(CilOpCodes.Ldloc, rest);
            il.Add(CilOpCodes.Ldc_I8, unchecked((long)value));
            il.Add(CilOpCodes.Bne_Un, other);
            il.Add(CilOpCodes.Ldstr, name);
            il.Add(CilOpCodes.Ret);
            other.Instruction = il.Add(CilOpCodes.Nop);
        }

        var joined = importer.ImportMethod(
            typeof(string).GetMethod(nameof(string.Concat), [typeof(string), typeof(string), typeof(string)])!);
        foreach (var (value, name) in descending)
        {
            var skip = new CilInstructionLabel();
            var first = new CilInstructionLabel();
            il.Add(CilOpCodes.Ldloc, rest);
            il.Add(CilOpCodes.Ldc_I8, unchecked((long)value));
            il.Add(CilOpCodes.And);
            il.Add(CilOpCodes.Ldc_I8, unchecked((long)value));
            il.Add(CilOpCodes.Bne_Un, skip);
            il.Add(CilOpCodes.Ldloc, rest);
            il.Add(CilOpCodes.Ldc_I8, unchecked((long)~value));
            il.Add(CilOpCodes.And);
            il.Add(CilOpCodes.Stloc, rest);
            il.Add(CilOpCodes.Ldloc, text);
            il.Add(CilOpCodes.Brfalse, first);
            il.Add(CilOpCodes.Ldstr, name);
            il.Add(CilOpCodes.Ldstr, ", ");
            il.Add(CilOpCodes.Ldloc, text);
            il.Add(CilOpCodes.Call, joined);
            il.Add(CilOpCodes.Stloc, text);
            il.Add(CilOpCodes.Br, skip);
            first.Instruction = il.Add(CilOpCodes.Ldstr, name);
            il.Add(CilOpCodes.Stloc, text);
            skip.Instruction = il.Add(CilOpCodes.Nop);
        }

        // Bits no member names leave the value written as its number.
        var asNumber = new CilInstructionLabel();
        il.Add(CilOpCodes.Ldloc, rest);
        il.Add(CilOpCodes.Brfalse, asNumber);
        il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Stloc, number);
        il.Add(CilOpCodes.Ldloca, number);
        il.Add(CilOpCodes.Call, new MemberReference(underlying.Type, "ToString",
            MethodSignature.CreateInstance(corlib.String)));
        il.Add(CilOpCodes.Ret);
        asNumber.Instruction = il.Add(CilOpCodes.Ldloc, text);
        il.Add(CilOpCodes.Ret);
        il.OptimizeMacros();

        Holder(module).Methods.Add(routine);

        return routine;
    }

    private static ulong Mask(ElementType underlying)
    {
        return underlying switch
        {
            ElementType.I1 or ElementType.U1 => 0xFF,
            ElementType.I2 or ElementType.U2 => 0xFFFF,
            ElementType.I4 or ElementType.U4 => 0xFFFF_FFFF,
            _ => ulong.MaxValue
        };
    }

    private static ulong Read(byte[] data)
    {
        var value = 0UL;
        for (var at = data.Length - 1; at >= 0; at--) value = (value << 8) | data[at];

        return value;
    }

    private static TypeDefinition Holder(ModuleDefinition module)
    {
        if (module.TopLevelTypes.FirstOrDefault(type => type.Namespace is null && type.Name == HolderName) is { } kept)
            return kept;

        var holder = new TypeDefinition(null, HolderName,
            TypeAttributes.NotPublic | TypeAttributes.Abstract | TypeAttributes.Sealed,
            module.CorLibTypeFactory.Object.Type);
        module.TopLevelTypes.Add(holder);

        return holder;
    }
}
