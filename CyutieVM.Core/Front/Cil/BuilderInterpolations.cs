using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Cil.Extensions;
using CyutieVM.Core.Front.Cil.Patterns;

namespace CyutieVM.Core.Front.Cil;

/// <summary>
///     Rewrites an interpolated string appended to a string builder into the shape
///     <see cref="InterpolatedStringRewrite" /> lowers.
/// </summary>
internal sealed class BuilderInterpolations
{
    private readonly CilMethodBody _body;
    private readonly TypeReference _handler;
    private readonly CorLibTypeFactory _corlib;

    private BuilderInterpolations(CilMethodBody body, TypeReference handler, CorLibTypeFactory corlib)
    {
        _body = body;
        _handler = handler;
        _corlib = corlib;
    }

    public static void Run(ModuleDefinition module)
    {
        var corlib = module.CorLibTypeFactory;
        var handler = new TypeReference(
            module, corlib.CorLibScope, "System.Runtime.CompilerServices", "DefaultInterpolatedStringHandler");

        foreach (var method in module.GetAllTypes().SelectMany(type => type.Methods))
        {
            if (method.CilMethodBody is not { } body) continue;
            if (body.LocalVariables.Any(local => IsBuilderHandler(local.VariableType)))
                new BuilderInterpolations(body, handler, corlib).Rewrite();
        }
    }

    private void Rewrite()
    {
        foreach (var local in _body.LocalVariables.Where(local => IsBuilderHandler(local.VariableType)))
            local.VariableType = _handler.ToTypeSignature(true);

        var code = _body.Instructions;
        for (var at = 0; at < code.Count; at++)
        {
            if (code[at].Operand is not IMethodDescriptor member) continue;

            if (IsBuilderHandler(OwnerOf(member)))
            {
                if (member.Name == ".ctor") at = Construct(at, member);
                else code[at].Operand = Moved(member);
            }
            else if (member is MemberReference { Parent: ITypeDefOrRef builder } append && IsBuilderAppend(append))
            {
                at = Finish(at, builder, append);
            }
        }
    }

    // The builder argument is dropped because the final append passes it again. A read of the receiver's local is
    // removed to keep the shape the interpolation rewrite reads. Any other push is popped.
    private int Construct(int at, IMethodDescriptor constructor)
    {
        var code = _body.Instructions;
        var parameters = constructor.Signature!.ParameterTypes;
        TypeSignature[] kept = [.. parameters.Take(2), .. parameters.Skip(3)];
        var replacement = new MemberReference(_handler, ".ctor", MethodSignature.CreateInstance(_corlib.Void, kept));
        var opCode = code[at].OpCode;

        var call = code[at];
        if (LiftedBody.Of(_body).Stack.Find(call, parameters.Count - 3) is { } read
            && (read.IsLdloc() || read.IsLdarg())
            && !StackedBoxRewrite.IsTargeted(_body, read))
        {
            code.Remove(read);
            call.Become(opCode, replacement);
            return code.IndexOf(call);
        }

        if (parameters.Count == 4)
        {
            var provider = _body.Declare(new CilLocalVariable(parameters[3]));
            code[at].Become(CilOpCodes.Stloc, provider);
            code.Insert(++at, new CilInstruction(CilOpCodes.Pop));
            code.Insert(++at, new CilInstruction(CilOpCodes.Ldloc, provider));
        }
        else
        {
            code[at].Become(CilOpCodes.Pop, null);
        }

        code.Insert(++at, new CilInstruction(opCode, replacement));

        return at;
    }

    // The append takes the handler's text. A provider passed to it already formatted the holes and is dropped.
    private int Finish(int at, ITypeDefOrRef builder, MemberReference append)
    {
        var code = _body.Instructions;
        var signature = (MethodSignature)append.Signature!;

        code[at].Become(CilOpCodes.Call,
            new MemberReference(_handler, "ToStringAndClear", MethodSignature.CreateInstance(_corlib.String)));

        if (signature.ParameterTypes.Count == 2)
        {
            var text = _body.Declare(new CilLocalVariable(_corlib.String));
            code.Insert(++at, new CilInstruction(CilOpCodes.Stloc, text));
            code.Insert(++at, new CilInstruction(CilOpCodes.Pop));
            code.Insert(++at, new CilInstruction(CilOpCodes.Ldloc, text));
        }

        var appendText = new MemberReference(
            builder, append.Name, MethodSignature.CreateInstance(signature.ReturnType, [_corlib.String]));
        code.Insert(++at, new CilInstruction(CilOpCodes.Callvirt, appendText));

        return at;
    }

    // A member of the builder's handler has a member of the same name and signature on the default handler.
    private object Moved(IMethodDescriptor member)
    {
        return member switch
        {
            MethodSpecification { Method: MemberReference generic, Signature: { } arguments } =>
                new MethodSpecification(Moved(generic), arguments),
            MemberReference reference => Moved(reference),
            _ => member
        };
    }

    private MemberReference Moved(MemberReference member)
    {
        return new MemberReference(_handler, member.Name, member.Signature as MemberSignature);
    }

    private static bool IsBuilderAppend(MemberReference member)
    {
        return member.Name?.ToString() is "Append" or "AppendLine"
               && member.Parent is ITypeDefOrRef owner && owner.IsTypeOf("System.Text", "StringBuilder")
               && member.Signature is MethodSignature { ParameterTypes: [.., ByReferenceTypeSignature passed] }
               && IsBuilderHandler(passed.BaseType);
    }

    private static bool IsBuilderHandler(ITypeDescriptor? type)
    {
        return type is not null
               && type.Name == "AppendInterpolatedStringHandler"
               && type.DeclaringType?.IsTypeOf("System.Text", "StringBuilder") == true;
    }

    private static ITypeDescriptor? OwnerOf(IMethodDescriptor member)
    {
        return member is MethodSpecification { Method: { } generic } ? generic.DeclaringType : member.DeclaringType;
    }
}
