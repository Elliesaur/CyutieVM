using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Cil.Patterns;
using CyutieVM.Core.Front.Rewriting;
using CyutieVM.Core.Front.Structs;

namespace CyutieVM.Core.Front.Cil;

/// <summary>
///     Turns a base constructor or base member call on a program class derived from a framework class into a method of
///     the class that the host runs on the object's holder.
/// </summary>
internal sealed class FrameworkBaseCallRewrite : IInputRewrite
{
    private readonly Dictionary<string, MethodDefinition> _shims = new(StringComparer.Ordinal);

    public void Apply(RewriteContext context)
    {
        foreach (var type in context.Module.GetAllTypes().ToList())
        {
            if (type.IsValueType || type.IsInterface || type.GenericParameters.Count > 0 || HostShims.IsHolder(type))
                continue;
            if (type.BaseType is not { } framework || framework is TypeDefinition
                || !FrameworkBaseState.HoldsState(framework))
                continue;

            // Methods kept as CLR code make their base calls on a real CLR object.
            foreach (var method in type.Methods.ToList())
                if (method is { IsStatic: false, CilMethodBody: { } body } && !context.Unselected.Contains(method)
                    && !context.Options.NativeMethods.Contains(method))
                    Rewrite(context.Shims, type, framework, body);
        }
    }

    // Only a `call` on the object itself is a base call. The stack already has the shim's parameters in order and only
    // the operand changes.
    private void Rewrite(HostShims shims, TypeDefinition type, ITypeDefOrRef framework, CilMethodBody body)
    {
        var stack = LiftedBody.Of(body).Stack;
        List<(CilInstruction Call, IMethodDefOrRef Member)> calls = [];
        foreach (var call in body.Instructions)
            if (call is
                {
                    OpCode.Code: CilCode.Call,
                    Operand: IMethodDefOrRef { Signature: { HasThis: true } signature } member
                }
                && member.DeclaringType?.FullName == framework.FullName
                && stack.Find(call, signature.ParameterTypes.Count) is { } receiver
                && receiver.IsLdarg() && receiver.GetParameterIndex() == 0)
                calls.Add((call, member));

        foreach (var (call, member) in calls) call.Operand = ShimOf(shims, type, member);
    }

    private MethodDefinition ShimOf(HostShims shims, TypeDefinition type, IMethodDefOrRef member)
    {
        var key = $"{type.FullName}|{member.FullName}";
        if (_shims.TryGetValue(key, out var known)) return known;

        var generics = GenericContext.FromMethod(member);
        var signature = member.Signature!;
        TypeSignature[] taken =
        [
            type.ToTypeSignature(), .. signature.ParameterTypes.Select(one => one.InstantiateGenericTypes(generics))
        ];
        var constructs = member.Name == ".ctor";
        var shim = shims.AddTo(type, constructs ? "Construct" : "Base",
            MethodSignature.CreateStatic(signature.ReturnType.InstantiateGenericTypes(generics), taken),
            $"{member.FullName} runs on the host's object as the base of {type.FullName} because the engine holds the "
            + "objects of that type");

        // A constructor can run on the holder like a chained base constructor.
        var code = shim.CilMethodBody!.Instructions;
        foreach (var parameter in shim.Parameters) code.Add(CilOpCodes.Ldarg, parameter);
        code.Add(CilOpCodes.Call, member);
        code.Add(CilOpCodes.Ret);
        _shims[key] = shim;

        return shim;
    }
}
