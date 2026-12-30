using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Cil.Extensions;
using CyutieVM.Core.Front.Cil.Patterns;
using CyutieVM.Core.Front.Metadata.Extensions;
using CyutieVM.Core.Front.Rewriting;

namespace CyutieVM.Core.Front.Cil;

/// <summary>
///     Replaces a <c>constrained.</c> call of a static interface member with the concrete type's operator or member
///     once the type is known.
/// </summary>
internal sealed class StaticAbstractCallRewrite : SiteRewrite<StaticAbstractCallRewrite.Site>
{
    protected override bool MayHold(RewriteContext context, CilMethodBody body)
    {
        return body.Instructions.Any(instruction => instruction.OpCode.Code == CilCode.Constrained);
    }

    protected override IEnumerable<Site> Sites(RewriteContext context, LiftedBody body)
    {
        var instructions = body.Body.Instructions;
        for (var at = 1; at < instructions.Count; at++)
            if (instructions[at - 1] is { OpCode.Code: CilCode.Constrained, Operand: ITypeDefOrRef constrained } prefix
                && instructions[at] is { OpCode.Code: CilCode.Call, Operand: IMethodDescriptor member } call
                && member.Signature is { HasThis: false }
                && FindReplacement(context.Module, constrained, member) is { } result)
                yield return new Site(prefix, call, result);
    }

    protected override void Rewrite(RewriteContext context, CilMethodBody body, Site site)
    {
        site.Prefix.Become(CilOpCodes.Nop, null);
        site.Call.Become(site.Result[0].OpCode, site.Result[0].Operand);
        var at = body.Instructions.IndexOf(site.Call);
        for (var next = 1; next < site.Result.Count; next++)
        {
            var (opCode, operand) = site.Result[next];
            body.Instructions.Insert(at + next, new CilInstruction(opCode, operand));
        }
    }

    protected override void Finish(CilMethodBody body)
    {
        body.SizeBranches();
    }

    private static List<(CilOpCode OpCode, object? Operand)>? FindReplacement(
        ModuleDefinition module, ITypeDefOrRef constrained, IMethodDescriptor member)
    {
        var name = member.Name?.Value ?? string.Empty;
        if (module.CorLibTypeFactory.FromType(constrained) is { } primitive
            && PrimitiveNumbers.FindReplacement(primitive.ElementType, name) is { } instructions)
            return instructions;

        return Implemented(module, constrained, member) is { } implemented
            ? [(CilOpCodes.Call, implemented)]
            : null;
    }

    private static IMethodDescriptor? Implemented(ModuleDefinition module, ITypeDefOrRef constrained,
        IMethodDescriptor member)
    {
        if (constrained.ResolveDefinition() is not { } type || member.Signature is not { } declared) return null;

        var interfaceType = member.DeclaringType as ITypeDefOrRef;
        var context = interfaceType is TypeSpecification { Signature: GenericInstanceTypeSignature instance }
            ? new GenericContext(instance, null)
            : default;
        var wanted = declared.InstantiateGenericTypes(context);

        var found = type.Methods.FirstOrDefault(candidate =>
                        candidate is { IsStatic: true, IsPublic: true, Signature: { } signature }
                        && candidate.Name == member.Name
                        && Matches(signature, wanted))
                    ?? type.MethodImplementations.FirstOrDefault(implementation =>
                        implementation.Declaration?.Name == member.Name
                        && implementation.Declaration?.DeclaringType?.FullName == interfaceType?.FullName)
                        .Body as MethodDefinition;
        // A framework type's private explicit implementation cannot be called directly.
        if (found is null || (!ReferenceEquals(found.DeclaringModule, module) && !found.IsPublic)) return null;

        var imported = ReferenceEquals(found.DeclaringModule, module)
            ? found
            : (IMethodDefOrRef)module.DefaultImporter.ImportMethod(found);

        return member is MethodSpecification { Signature: { } arguments }
            ? imported.MakeGenericInstanceMethod([.. arguments.TypeArguments])
            : imported;
    }

    private static bool Matches(MethodSignature signature, MethodSignature wanted)
    {
        return signature.GenericParameterCount == wanted.GenericParameterCount
               && signature.ParameterTypes.Count == wanted.ParameterTypes.Count
               && SignatureComparer.Default.Equals(signature.ReturnType, wanted.ReturnType)
               && signature.ParameterTypes.Zip(wanted.ParameterTypes)
                   .All(pair => SignatureComparer.Default.Equals(pair.First, pair.Second));
    }

    internal sealed record Site(
        CilInstruction Prefix, CilInstruction Call, IReadOnlyList<(CilOpCode OpCode, object? Operand)> Result);
}
