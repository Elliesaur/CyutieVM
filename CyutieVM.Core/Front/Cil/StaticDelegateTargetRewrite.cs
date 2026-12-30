using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Front.Rewriting;
using CyutieVM.Core.Front.Structs;

namespace CyutieVM.Core.Front.Cil;

/// <summary>
///     Wraps a static delegate target in an instance method that ignores its receiver. A dissolved delegate requires a
///     receiver.
/// </summary>
internal sealed class StaticDelegateTargetRewrite : IInputRewrite
{
    public void Apply(RewriteContext context)
    {
        var module = context.Module;
        TypeDefinition? holder = null;
        var wrappers = new Dictionary<IMethodDefOrRef, MethodDefinition>(SignatureComparer.Default);
        var targets = new Dictionary<MethodDefinition, IMethodDefOrRef>();

        foreach (var type in module.GetAllTypes().ToArray())
        foreach (var method in type.Methods.ToArray())
        {
            if (method.CilMethodBody is not { } body) continue;

            for (var i = 0; i < body.Instructions.Count - 1; i++)
            {
                var instruction = body.Instructions[i];

                if (instruction.OpCode.Code != CilCode.Ldftn) continue;
                if (instruction.Operand is not IMethodDefOrRef target) continue;

                // A ldftn that feeds no delegate constructor is a function pointer. It must keep the method itself.
                if (body.Instructions[i + 1] is not
                        { OpCode.Code: CilCode.Newobj, Operand: IMethodDefOrRef constructed }
                    || !DelegateShape.IsDelegateConstructor(constructed)) continue;

                if (!Wrappable(target)) continue;

                holder ??= AddHolder(module);

                if (!wrappers.TryGetValue(target, out var wrapper))
                {
                    wrapper = WrapperFor(holder, target, wrappers.Count);
                    wrappers[target] = wrapper;
                    targets[wrapper] = target;
                }

                instruction.Operand = wrapper;
            }
        }

        context.DelegateWrappers = targets;
    }

    /// <summary>Undoes <see cref="Apply" /> in the given bodies.</summary>
    public static void Restore(
        IReadOnlyDictionary<MethodDefinition, IMethodDefOrRef> wrappers,
        IEnumerable<MethodDefinition> kept)
    {
        if (wrappers.Count == 0) return;

        foreach (var method in kept)
        {
            if (method.CilMethodBody is not { } body) continue;

            foreach (var instruction in body.Instructions)
            {
                if (instruction.OpCode.Code != CilCode.Ldftn) continue;
                if (instruction.Operand is not MethodDefinition wrapper) continue;
                if (!wrappers.TryGetValue(wrapper, out var target)) continue;

                instruction.Operand = target;
            }
        }
    }

    private static bool Wrappable(IMethodDefOrRef target)
    {
        return target switch
        {
            MethodDefinition definition => definition is
            {
                IsStatic: true,
                Signature: not null,
                GenericParameters.Count: 0,
                DeclaringType.GenericParameters.Count: 0
            },
            MemberReference { Parent: TypeReference, Signature: MethodSignature { HasThis: false } signature } =>
                signature.GenericParameterCount == 0 && !GenericMentions.In(signature),
            _ => false
        };
    }

    private static TypeDefinition AddHolder(ModuleDefinition module)
    {
        var holder = new TypeDefinition(
            null,
            " calls",
            TypeAttributes.NotPublic | TypeAttributes.Sealed | TypeAttributes.Class,
            module.CorLibTypeFactory.Object.Type);

        module.TopLevelTypes.Add(holder);

        return holder;
    }

    private static MethodDefinition WrapperFor(
        TypeDefinition holder, IMethodDefOrRef target, int ordinal)
    {
        var signature = target.Signature!;
        var wrapper = new MethodDefinition(
            $"<call>${ordinal}",
            MethodAttributes.Assembly | MethodAttributes.HideBySig,
            MethodSignature.CreateInstance(signature.ReturnType, signature.ParameterTypes));

        holder.Methods.Add(wrapper);

        var body = new CilMethodBody();
        for (var i = 0; i < signature.ParameterTypes.Count; i++)
            body.Instructions.Add(CilOpCodes.Ldarg, wrapper.Parameters[i]);

        body.Instructions.Add(CilOpCodes.Call, target);
        body.Instructions.Add(CilOpCodes.Ret);
        body.Instructions.CalculateOffsets();

        wrapper.CilMethodBody = body;

        return wrapper;
    }
}
