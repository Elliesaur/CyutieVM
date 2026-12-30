using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Front.Cil.Extensions;
using CyutieVM.Core.Front.Cil.Patterns;
using CyutieVM.Core.Front.Metadata;
using CyutieVM.Core.Front.Reflection;
using CyutieVM.Core.Front.Rewriting;

namespace CyutieVM.Core.Front.Cil;

/// <summary>Replaces each read of the names or values of one of the program's enums with the result.</summary>
internal sealed class EnumMembersRewrite : IInputRewrite
{
    public void Apply(RewriteContext context)
    {
        var module = context.Module;

        foreach (var type in module.GetAllTypes())
        foreach (var method in type.Methods)
            if (method.CilMethodBody is { } body && body.Instructions.Any(IsReading))
                Rewrite(module, body);
    }

    /// <summary>Returns an enum's members in the framework's order of their unsigned values.</summary>
    internal static IReadOnlyList<FieldDefinition> MembersOf(TypeDefinition read)
    {
        return read.Fields
            .Where(field => field is { IsStatic: true, IsLiteral: true, Constant: not null })
            .OrderBy(field => unchecked((ulong)Bits(field)))
            .ToList();
    }

    internal static long Bits(FieldDefinition member)
    {
        var value = member.Constant!.InterpretData();

        return value is ulong large ? unchecked((long)large) : Convert.ToInt64(value);
    }

    private static void Rewrite(ModuleDefinition module, CilMethodBody body)
    {
        var instructions = body.Instructions;
        instructions.ExpandMacros();
        foreach (var call in instructions.Where(IsReading).ToList())
        {
            // Each replacement changes the body and it is lifted again for the next. A name lookup pushes the value
            // after the type.
            var callee = (IMethodDescriptor)call.Operand!;
            var named = callee.Name == nameof(Enum.GetName);
            var typed = callee is MethodSpecification
                ? null
                : ReflectionSiteLowering.OwnTypeof(LiftedBody.Of(body), call, named ? 1 : 0);
            var read = callee is MethodSpecification { Signature.TypeArguments: [var argument] }
                ? OwnDefinitions.FindType(argument)
                : typed?.Type;
            if (read is not { IsEnum: true }) continue;

            // An object argument is rewritten only if its box contains the enum or an integral number. Those are
            // compared by bits as the framework does. Other calls are left to the framework.
            var boxing = named && typed is not null ? LiftedBody.Of(body).Stack.Find(call, 0) : null;
            var held = typed is null
                ? UnderlyingOf(read)
                : boxing is { OpCode.Code: CilCode.Box, Operand: ITypeDefOrRef boxed } ? IntegralOf(boxed, read) : null;
            if (named && held is null) continue;

            foreach (var making in typed?.Making ?? []) making.ReplaceWithNop();
            boxing?.ReplaceWithNop();

            var returned = named
                ? BuildName(body, read, held!.Value)
                : BuildMemberArray(module, read, callee.Name == nameof(Enum.GetNames));
            call.ReplaceWith(returned[0].OpCode, returned[0].Operand);
            instructions.InsertRange(instructions.IndexOf(call) + 1, returned[1..]);
        }

        instructions.OptimizeMacros();
    }

    // Values are sign extended to 64 bits and compared in the framework's order. The first of equal members wins.
    private static CilInstruction[] BuildName(CilMethodBody body, TypeDefinition read, ElementType held)
    {
        var value = body.Declare(new CilLocalVariable(read.DeclaringModule!.CorLibTypeFactory.Int64));
        var end = new CilInstruction(CilOpCodes.Nop);
        List<CilInstruction> returned =
        [
            new(IsUnsigned(held) ? CilOpCodes.Conv_U8 : CilOpCodes.Conv_I8),
            new(CilOpCodes.Stloc, value)
        ];

        List<CilInstruction> names = [];
        foreach (var member in MembersOf(read))
        {
            var name = new CilInstruction(CilOpCodes.Ldstr, member.Name!.Value);
            returned.AddRange(
            [
                new CilInstruction(CilOpCodes.Ldloc, value),
                new CilInstruction(CilOpCodes.Ldc_I8, Bits(member)),
                new CilInstruction(CilOpCodes.Beq, new CilInstructionLabel(name))
            ]);
            names.AddRange([name, new CilInstruction(CilOpCodes.Br, new CilInstructionLabel(end))]);
        }

        returned.Add(new CilInstruction(CilOpCodes.Ldnull));
        returned.Add(new CilInstruction(CilOpCodes.Br, new CilInstructionLabel(end)));
        returned.AddRange(names);
        returned.Add(end);

        return [.. returned];
    }

    private static ElementType? UnderlyingOf(TypeDefinition enumeration)
    {
        return enumeration.GetEnumUnderlyingType()?.ElementType;
    }

    private static ElementType? IntegralOf(ITypeDefOrRef boxed, TypeDefinition read)
    {
        if (OwnDefinitions.FindType(boxed) is { } own) return ReferenceEquals(own, read) ? UnderlyingOf(read) : null;

        var element = boxed.ToTypeSignature(true).ElementType;

        return element is ElementType.I1 or ElementType.I2 or ElementType.I4 or ElementType.I8 or ElementType.U1
            or ElementType.U2 or ElementType.U4 or ElementType.U8
            ? element
            : null;
    }

    private static bool IsUnsigned(ElementType element)
    {
        return element is ElementType.U1 or ElementType.U2 or ElementType.U4 or ElementType.U8;
    }

    private static CilInstruction[] BuildMemberArray(ModuleDefinition module, TypeDefinition read, bool names)
    {
        var members = MembersOf(read);
        var element = names ? module.CorLibTypeFactory.String.Type : read;
        var wide = read.GetEnumUnderlyingType()?.ElementType is ElementType.I8 or ElementType.U8;

        List<CilInstruction> returned =
        [
            new(CilOpCodes.Ldc_I4, members.Count),
            new(CilOpCodes.Newarr, element)
        ];
        for (var at = 0; at < members.Count; at++)
        {
            var value = Bits(members[at]);
            returned.AddRange(
            [
                new CilInstruction(CilOpCodes.Dup),
                new CilInstruction(CilOpCodes.Ldc_I4, at),
                names
                    ? new CilInstruction(CilOpCodes.Ldstr, members[at].Name!.Value)
                    : wide
                        ? new CilInstruction(CilOpCodes.Ldc_I8, value)
                        : new CilInstruction(CilOpCodes.Ldc_I4, unchecked((int)value)),
                new CilInstruction(CilOpCodes.Stelem, element)
            ]);
        }

        return [.. returned];
    }

    private static bool IsReading(CilInstruction instruction)
    {
        if (instruction is not { OpCode.Code: CilCode.Call, Operand: IMethodDescriptor callee }
            || callee.DeclaringType?.IsTypeOf("System", "Enum") != true)
            return false;

        var generic = callee is MethodSpecification;
        var taken = callee.Signature?.ParameterTypes.Count;

        return callee.Name?.Value switch
        {
            nameof(Enum.GetNames) or nameof(Enum.GetValues) => taken == (generic ? 0 : 1),
            nameof(Enum.GetName) => taken == (generic ? 1 : 2),
            _ => false
        };
    }
}
