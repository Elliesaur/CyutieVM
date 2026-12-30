using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Cil.Extensions;
using CyutieVM.Core.Front.Cil.Patterns;
using CyutieVM.Core.Front.Metadata;
using CyutieVM.Core.Front.Metadata.Extensions;
using CyutieVM.Core.Front.Rewriting;

namespace CyutieVM.Core.Front.Cil;

/// <summary>Replaces a read of a framework field with a call of a method that the host runs to read it.</summary>
internal sealed class FrameworkFieldRewrite : IInputRewrite
{
    private readonly Dictionary<string, MethodDefinition> _readers = new(StringComparer.Ordinal);

    public void Apply(RewriteContext context)
    {
        var module = context.Module;
        // Shims read framework fields themselves.
        var bodies = module.GetAllTypes()
            .Where(type => !HostShims.IsHolder(type))
            .SelectMany(type => type.Methods)
            .Select(method => method.CilMethodBody)
            .OfType<CilMethodBody>()
            .Where(body => body.Instructions.Any(IsFrameworkRead))
            .ToList();
        foreach (var body in bodies) Rewrite(context.Shims, body);
    }

    private void Rewrite(HostShims shims, CilMethodBody body)
    {
        // Find every read before rewriting because a rewrite changes the flow that finding reads.
        var stack = LiftedBody.Of(body).Stack;
        List<(CilInstruction Read, CilInstruction? Receiver)> reads = [];
        foreach (var read in body.Instructions.Where(IsFrameworkRead))
        {
            if (read.OpCode.Code is not (CilCode.Ldfld or CilCode.Ldflda))
            {
                reads.Add((read, null));
                continue;
            }

            // A field of a struct is read from its value. The address of a local or an argument becomes a load of it
            // and other addresses are left alone.
            var receiver = stack.Find(read, 0);
            if (receiver is { OpCode.Code: CilCode.Ldloca or CilCode.Ldloca_S or CilCode.Ldarga or CilCode.Ldarga_S })
            {
                if (stack.FindSoleAddress(read, 0) is not { } address) continue;

                reads.Add((read, address));
            }
            else if (receiver is not null && receiver.OpCode.Code is not (CilCode.Ldflda or CilCode.Ldsflda
                         or CilCode.Ldelema))
            {
                reads.Add((read, null));
            }
        }

        var code = body.Instructions;
        foreach (var (read, receiver) in reads)
        {
            var field = (MemberReference)read.Operand!;
            receiver?.BecomeValueLoad();
            var address = read.OpCode.Code is CilCode.Ldsflda or CilCode.Ldflda;
            read.Become(CilOpCodes.Call, ReaderOf(shims, field, read.OpCode.Code is CilCode.Ldfld or CilCode.Ldflda));
            if (!address) continue;

            // A call on the field's value gets the address of a copy like on a read only field.
            var copy = body.Declare(new CilLocalVariable(FieldTypeOf(field)));
            code.InsertRange(code.IndexOf(read) + 1,
                [new CilInstruction(CilOpCodes.Stloc, copy), new CilInstruction(CilOpCodes.Ldloca, copy)]);
        }

        code.CalculateOffsets();
    }

    // A static field's reader takes no argument and a struct field's reader takes the struct.
    private MethodDefinition ReaderOf(HostShims shims, MemberReference field, bool instance)
    {
        if (_readers.TryGetValue(field.FullName, out var known)) return known;

        var owner = (field.Parent as TypeSpecification)?.Signature;
        var signature = instance && owner is not null
            ? MethodSignature.CreateStatic(FieldTypeOf(field), [owner])
            : MethodSignature.CreateStatic(FieldTypeOf(field));
        var reader = shims.Add("Read", signature,
            $"{field.FullName} is read by the host because only the framework holds that field");
        var body = reader.CilMethodBody!;
        if (instance)
        {
            body.Instructions.Add(CilOpCodes.Ldarg_0);
            body.Instructions.Add(CilOpCodes.Ldfld, field);
        }
        else
        {
            body.Instructions.Add(CilOpCodes.Ldsfld, field);
        }

        body.Instructions.Add(CilOpCodes.Ret);
        _readers[field.FullName] = reader;

        return reader;
    }

    private static TypeSignature FieldTypeOf(MemberReference field)
    {
        var declared = ((FieldSignature)field.Signature!).FieldType;

        return field.Parent is TypeSpecification { Signature: GenericInstanceTypeSignature generic }
            ? declared.InstantiateGenericTypes(GenericContext.FromType(generic))
            : declared;
    }

    // The owner must not be the program's or refer to a program struct. A reader is a static method and cannot use the
    // generic parameters of its caller.
    private static bool IsFrameworkRead(CilInstruction instruction)
    {
        if (instruction.Operand is not MemberReference { IsField: true, Signature: FieldSignature, Parent: { } owner })
            return false;

        return instruction.OpCode.Code switch
        {
            CilCode.Ldsfld or CilCode.Ldsflda => IsFramework(owner),
            CilCode.Ldfld => IsFrameworkStruct(owner),
            // A copy's address can replace the field's only if nothing writes through it. A member called on a
            // primitive never does.
            CilCode.Ldflda => IsFrameworkStruct(owner)
                              && CorLibScalars.ElementTypeOf(FieldTypeOf((MemberReference)instruction.Operand))
                                  is not null,
            _ => false
        };
    }

    private static bool IsFrameworkStruct(IMemberRefParent owner)
    {
        return IsFramework(owner) && owner is TypeSpecification
        {
            Signature: GenericInstanceTypeSignature { IsValueType: true }
        };
    }

    private static bool IsFramework(IMemberRefParent owner)
    {
        return owner switch
        {
            TypeReference => true,
            TypeSpecification { Signature: GenericInstanceTypeSignature generic } =>
                generic.GenericType is not TypeDefinition
                && !generic.TypeArguments.Any(
                    argument => IsOwnStruct(argument) || argument.NamesGenericParameter()),
            _ => false
        };
    }

    private static bool IsOwnStruct(TypeSignature type)
    {
        return type is TypeDefOrRefSignature { Type: TypeDefinition { IsValueType: true, IsEnum: false } };
    }
}
