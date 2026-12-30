using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Cil.Extensions;
using CyutieVM.Core.Front.Cil.Patterns;
using CyutieVM.Core.Front.Metadata;
using CyutieVM.Core.Front.Metadata.Extensions;
using CyutieVM.Core.Front.Rewriting;
using Echo.Ast;
using Echo.Ast.Patterns;

namespace CyutieVM.Core.Front.Cil;

/// <summary>
///     Calls the string overload of a framework member where it gets a span of characters. The engine passes the host
///     no span.
/// </summary>
internal sealed class SpanOverloadRewrite : SiteRewrite<SpanOverloadRewrite.Site>
{
    private static readonly CaptureGroup<CilInstruction> Made = new("made");
    private static readonly CaptureGroup<CilInstruction> Address = new("address");

    private static readonly CilInstructionPattern Spanned = new(
        operand => operand is MemberReference { Signature: MethodSignature signature } callee
                   && OwnDefinitions.FindMethod(callee) is null
                   && signature.ParameterTypes.Any(IsCharSpan),
        CilCode.Call, CilCode.Callvirt, CilCode.Newobj);

    protected override bool MayHold(RewriteContext context, CilMethodBody body)
    {
        return body.Instructions.Any(one => IsSpanOfText(one) || IsSpanOfCharacter(one));
    }

    protected override IEnumerable<Site> Sites(RewriteContext context, LiftedBody body)
    {
        var span = Span(body);
        foreach (var call in body.Body.Instructions.Where(Spanned.Matches))
        {
            var callee = (MemberReference)call.Operand!;
            var signature = (MethodSignature)callee.Signature!;
            if (SpanArguments(body, span, call, signature) is { } spans
                && StringOverload(context.Module, callee, signature) is { } overload)
                yield return new Site(call, overload, spans);
        }
    }

    protected override void Rewrite(RewriteContext context, CilMethodBody body, Site site)
    {
        site.Call.Operand = site.Overload;
        foreach (var span in site.Spans) ReplaceSpan(context.Module, span);
    }

    private static Pattern<Expression<CilInstruction>> Span(LiftedBody body)
    {
        var ofText = ExpressionPattern
            .Instruction(new CilInstructionPattern(null, CilCode.Call))
            .WithAnyArguments()
            .CaptureInstruction(Made);
        var ofCharacter = ExpressionPattern
            .Instruction(new CilInstructionPattern(null, CilCode.Newobj))
            .WithArguments(body.Made(ExpressionPattern
                .Instruction(new CilInstructionPattern(
                    null, CilCode.Ldloca, CilCode.Ldloca_S, CilCode.Ldarga, CilCode.Ldarga_S))
                .CaptureInstruction(Address)))
            .CaptureInstruction(Made);

        return body.Made(ofText | ofCharacter);
    }

    private static List<SpanArgument>? SpanArguments(
        LiftedBody body, Pattern<Expression<CilInstruction>> span, CilInstruction call, MethodSignature signature)
    {
        List<SpanArgument> spans = [];
        for (var at = 0; at < signature.ParameterTypes.Count; at++)
        {
            if (!IsCharSpan(signature.ParameterTypes[at])) continue;

            var match = body.Match(span, call, signature.ParameterTypes.Count - 1 - at);
            if (!match.IsSuccess) return null;

            var made = match.GetCaptures(Made)[0];
            var address = match.GetCaptures(Address).FirstOrDefault();
            var ofText = address is null && IsSpanOfText(made);
            var ofCharacter = address is not null && IsSpanOfCharacter(made)
                                                  && body.Stack.Consumers(address) is [_];
            if (body.Stack.Consumers(made) is not [{ Instruction: var consumer }] || consumer != call
                || !(ofText || ofCharacter))
                return null;

            spans.Add(new SpanArgument(made, address));
        }

        return spans;
    }

    private static void ReplaceSpan(ModuleDefinition module, SpanArgument span)
    {
        var corlib = module.CorLibTypeFactory;
        if (span.Address is { } address)
        {
            address.BecomeValueLoad();
            span.Made.Become(CilOpCodes.Call, new MemberReference(corlib.Char.Type, "ToString",
                MethodSignature.CreateStatic(corlib.String, [corlib.Char])));
            return;
        }

        var taken = ((IMethodDescriptor)span.Made.Operand!).Signature!.ParameterTypes.Count;
        if (taken == 1)
        {
            span.Made.Become(CilOpCodes.Nop, null);
            return;
        }

        TypeSignature[] parameters = taken == 2 ? [corlib.Int32] : [corlib.Int32, corlib.Int32];
        span.Made.Become(CilOpCodes.Callvirt, new MemberReference(corlib.String.Type, "Substring",
            MethodSignature.CreateInstance(corlib.String, parameters)));
    }

    private static IMethodDescriptor? StringOverload(
        ModuleDefinition module, MemberReference callee, MethodSignature signature)
    {
        var text = module.CorLibTypeFactory.String;
        TypeSignature[] wanted =
            [.. signature.ParameterTypes.Select(parameter => IsCharSpan(parameter) ? text : parameter)];

        return FrameworkOverload.Find(module, callee, signature, wanted);
    }

    private static bool IsSpanOfText(CilInstruction instruction)
    {
        if (instruction.OpCode.Code != CilCode.Call || instruction.Operand is not IMethodDescriptor called
                                                     || called.Signature is not { } signature
                                                     || !IsCharSpan(signature.ReturnType)
                                                     || signature.ParameterTypes is not [var text, ..]
                                                     || !text.IsTypeOf("System", "String"))
            return false;

        var converted = called.DeclaringType?.IsTypeOf("System", "String") == true && called.Name == "op_Implicit";
        var sliced = called.DeclaringType?.IsTypeOf("System", "MemoryExtensions") == true && called.Name == "AsSpan"
                     && signature.ParameterTypes.Skip(1).All(index => index.IsTypeOf("System", "Int32"));

        return converted || sliced;
    }

    private static bool IsSpanOfCharacter(CilInstruction instruction)
    {
        return instruction is { OpCode.Code: CilCode.Newobj, Operand: IMethodDescriptor made }
               && made.DeclaringType is TypeSpecification { Signature: { } owner } && IsCharSpan(owner)
               && made.Signature?.ParameterTypes is [ByReferenceTypeSignature];
    }

    private static bool IsCharSpan(TypeSignature type)
    {
        return type is GenericInstanceTypeSignature { TypeArguments: [var element] } span
               && span.IsReadOnlySpan()
               && element.IsTypeOf("System", "Char");
    }

    internal sealed record Site(CilInstruction Call, IMethodDescriptor Overload, List<SpanArgument> Spans);

    internal sealed record SpanArgument(CilInstruction Made, CilInstruction? Address);
}
