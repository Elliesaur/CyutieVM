using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Front.Metadata.Extensions;
using CyutieVM.Core.Front.Rewriting;
using CyutieVM.Core.Front.Structs;

namespace CyutieVM.Core.Front.Cil;

/// <summary>
///     Closes a delegate over a framework instance method on a class of the program's own that calls the method.
/// </summary>
internal sealed class HostReceiverDelegateRewrite : IInputRewrite
{
    public void Apply(RewriteContext context)
    {
        var module = context.Module;

        var closers = new Dictionary<IMethodDefOrRef, (MethodDefinition Made, MethodDefinition Calls)>(
            SignatureComparer.Default);

        foreach (var type in module.GetAllTypes().ToArray())
        foreach (var method in type.Methods.ToArray())
        {
            if (method.CilMethodBody is not { } body) continue;

            for (var i = 0; i < body.Instructions.Count - 1; i++)
            {
                var instruction = body.Instructions[i];
                if (instruction.OpCode.Code is not (CilCode.Ldftn or CilCode.Ldvirtftn)) continue;
                if (instruction.Operand is not MemberReference target || !Closable(target)) continue;

                if (body.Instructions[i + 1] is not
                        { OpCode.Code: CilCode.Newobj, Operand: IMethodDefOrRef constructed }
                    || !DelegateShape.IsDelegateConstructor(constructed)) continue;

                // For ldvirtftn the duplicated receiver is turned into the closing object. For ldftn the receiver is
                // underneath and the instruction becomes the construction followed by the address.
                var virtualized = instruction.OpCode.Code == CilCode.Ldvirtftn;
                if (virtualized && (i == 0 || body.Instructions[i - 1].OpCode.Code != CilCode.Dup)) continue;

                if (!closers.TryGetValue(target, out var closer))
                {
                    closer = Closing(module, target, closers.Count);
                    closers[target] = closer;
                }

                if (virtualized)
                {
                    var copy = body.Instructions[i - 1];
                    copy.OpCode = CilOpCodes.Newobj;
                    copy.Operand = closer.Made;
                    instruction.OpCode = CilOpCodes.Ldftn;
                    instruction.Operand = closer.Calls;
                    continue;
                }

                instruction.OpCode = CilOpCodes.Newobj;
                instruction.Operand = closer.Made;
                body.Instructions.Insert(i + 1, new CilInstruction(CilOpCodes.Ldftn, closer.Calls));
                i++;
            }
        }
    }

    private static bool Closable(MemberReference target)
    {
        if (target is not
            {
                Parent: TypeReference or TypeSpecification,
                Signature: MethodSignature { HasThis: true } signature
            })
            return false;
        if (signature.GenericParameterCount != 0 || target.DeclaringType is not { } declaring) return false;
        if (Receiver(declaring) is not { } receiver) return false;

        return !receiver.IsValueType
               && !receiver.IsTypeOf("System", "Object") && !receiver.IsTypeOf("System", "ValueType")
               && !GenericMentions.In(receiver)
               && !GenericMentions.In(Instantiated(target, signature));
    }

    private static MethodSignature Instantiated(MemberReference target, MethodSignature signature)
    {
        var generics = AsmResolver.DotNet.Signatures.GenericContext.FromMethod(target);

        return MethodSignature.CreateInstance(
            signature.ReturnType.InstantiateGenericTypes(generics),
            [.. signature.ParameterTypes.Select(type => type.InstantiateGenericTypes(generics))]);
    }

    private static TypeSignature? Receiver(ITypeDefOrRef declaring)
    {
        return declaring.ToResolvedSignature();
    }

    private static (MethodDefinition Made, MethodDefinition Calls) Closing(
        ModuleDefinition module, MemberReference target, int ordinal)
    {
        var corlib = module.CorLibTypeFactory;
        var signature = Instantiated(target, (MethodSignature)target.Signature!);
        var receiver = Receiver(target.DeclaringType!)
                       ?? throw new InvalidOperationException($"'{target.FullName}' has a receiver that does not resolve.");

        var closing = new TypeDefinition(
            null,
            $" receiver${ordinal}",
            TypeAttributes.NotPublic | TypeAttributes.Sealed | TypeAttributes.Class,
            corlib.Object.Type);
        var held = new FieldDefinition("held", FieldAttributes.Assembly | FieldAttributes.InitOnly, receiver);
        closing.Fields.Add(held);

        var made = new MethodDefinition(
            ".ctor",
            MethodAttributes.Assembly | MethodAttributes.HideBySig | MethodAttributes.SpecialName
            | MethodAttributes.RuntimeSpecialName,
            MethodSignature.CreateInstance(corlib.Void, [receiver]));
        made.Parameters.PullUpdatesFromMethodSignature();
        var making = new CilMethodBody();
        making.Instructions.Add(CilOpCodes.Ldarg_0);
        making.Instructions.Add(
            CilOpCodes.Call,
            new MemberReference(corlib.Object.Type, ".ctor", MethodSignature.CreateInstance(corlib.Void)));
        making.Instructions.Add(CilOpCodes.Ldarg_0);
        making.Instructions.Add(CilOpCodes.Ldarg_1);
        making.Instructions.Add(CilOpCodes.Stfld, held);
        making.Instructions.Add(CilOpCodes.Ret);
        made.CilMethodBody = making;
        closing.Methods.Add(made);

        var calls = new MethodDefinition(
            "Calls",
            MethodAttributes.Assembly | MethodAttributes.HideBySig,
            MethodSignature.CreateInstance(signature.ReturnType, signature.ParameterTypes));
        calls.Parameters.PullUpdatesFromMethodSignature();
        var body = new CilMethodBody();
        var il = body.Instructions;
        il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Ldfld, held);
        foreach (var parameter in calls.Parameters) il.Add(CilOpCodes.Ldarg, parameter);
        il.Add(CilOpCodes.Callvirt, target);
        il.Add(CilOpCodes.Ret);
        il.OptimizeMacros();
        calls.CilMethodBody = body;
        closing.Methods.Add(calls);

        module.TopLevelTypes.Add(closing);

        return (made, calls);
    }
}
