using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Cil.Extensions;
using CyutieVM.Core.Front.Cil.Patterns;
using CyutieVM.Core.Front.Rewriting;

namespace CyutieVM.Core.Front.Cil;

/// <summary>
///     Rewrites a read of a framework field that holds a constant into the instructions that build the value.
/// </summary>
internal sealed class FrameworkConstantRewrite : SiteRewrite<CilInstruction>
{
    // A read of `string.Empty` or of one of decimal's named constants.
    private static readonly CilInstructionPattern ConstantRead = new(IsConstantField, CilCode.Ldsfld, CilCode.Ldsflda);

    protected override bool MayHold(RewriteContext context, CilMethodBody body)
    {
        return body.Instructions.Any(ConstantRead.Matches);
    }

    protected override IEnumerable<CilInstruction> Sites(RewriteContext context, LiftedBody body)
    {
        return body.Body.Instructions.Where(ConstantRead.Matches);
    }

    // The read is reused as the first instruction of the value to keep branches to it valid.
    protected override void Rewrite(RewriteContext context, CilMethodBody body, CilInstruction read)
    {
        var code = body.Instructions;
        var field = (IFieldDescriptor)read.Operand!;
        var value = Value(context.Module, field);

        var address = read.OpCode.Code == CilCode.Ldsflda;
        read.Become(value[0].OpCode, value[0].Operand);
        var at = code.IndexOf(read);
        code.InsertRange(at + 1, value.Skip(1));
        if (!address) return;

        var copy = body.Declare(new CilLocalVariable(field.Signature!.FieldType));
        code.InsertRange(at + value.Length,
            [new CilInstruction(CilOpCodes.Stloc, copy), new CilInstruction(CilOpCodes.Ldloca, copy)]);
    }

    // C# writes 0m, 1m and -1m as reads of these fields and every other decimal as a constructor call.
    private static CilInstruction[] Value(ModuleDefinition module, IFieldDescriptor field)
    {
        return field.Name?.ToString() switch
        {
            "Empty" => [new CilInstruction(CilOpCodes.Ldstr, string.Empty)],
            "Zero" => Decimal(module, 0),
            "One" => Decimal(module, 1),
            "MinusOne" => Decimal(module, -1),
            "MaxValue" => Decimal(module, -1, -1, -1, false),
            "MinValue" => Decimal(module, -1, -1, -1, true),
            _ => throw new InvalidOperationException($"{field.FullName} holds no constant this rewrite knows.")
        };
    }

    private static CilInstruction[] Decimal(ModuleDefinition module, int value)
    {
        var corlib = module.CorLibTypeFactory;
        var constructor = new MemberReference(
            DecimalType(module), ".ctor", MethodSignature.CreateInstance(corlib.Void, [corlib.Int32]));

        return [CilInstruction.CreateLdcI4(value), new CilInstruction(CilOpCodes.Newobj, constructor)];
    }

    private static CilInstruction[] Decimal(ModuleDefinition module, int low, int middle, int high, bool negative)
    {
        var corlib = module.CorLibTypeFactory;
        var constructor = new MemberReference(DecimalType(module), ".ctor", MethodSignature.CreateInstance(
            corlib.Void, [corlib.Int32, corlib.Int32, corlib.Int32, corlib.Boolean, corlib.Byte]));

        return
        [
            CilInstruction.CreateLdcI4(low),
            CilInstruction.CreateLdcI4(middle),
            CilInstruction.CreateLdcI4(high),
            CilInstruction.CreateLdcI4(negative ? 1 : 0),
            CilInstruction.CreateLdcI4(0),
            new CilInstruction(CilOpCodes.Newobj, constructor)
        ];
    }

    private static ITypeDefOrRef DecimalType(ModuleDefinition module)
    {
        return new TypeReference(module, module.CorLibTypeFactory.CorLibScope, "System", "Decimal");
    }

    private static bool IsConstantField(object? operand)
    {
        if (operand is not IFieldDescriptor { DeclaringType: { } owner } field) return false;

        return owner.IsTypeOf("System", "String")
            ? field.Name == "Empty"
            : owner.IsTypeOf("System", "Decimal")
              && field.Name?.ToString() is "Zero" or "One" or "MinusOne" or "MaxValue" or "MinValue";
    }
}
