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

/// <summary>
///     Passes span arguments of framework members as arrays and copies back what was written. The engine passes the
///     host no reference into its memory.
/// </summary>
internal sealed class SpanCrossingRewrite : SiteRewrite<SpanCrossingRewrite.Site>
{
    protected override bool MayHold(RewriteContext context, CilMethodBody body)
    {
        return body.Instructions.Any(instruction => SpansTaken(instruction).Count > 0);
    }

    protected override IEnumerable<Site> Sites(RewriteContext context, LiftedBody body)
    {
        foreach (var call in body.Body.Instructions)
        {
            var spans = SpansTaken(call);
            if (spans.Count == 0) continue;

            var taken = ((IMethodDescriptor)call.Operand!).Signature!.ParameterTypes.Count;
            List<Argument> arguments = [];
            foreach (var (position, span) in spans)
            {
                if (body.Stack.Find(call, taken - 1 - position) is not { } producer) break;

                arguments.Add(new Argument(producer, span, IsArrayConversion(body, producer, call)));
            }

            if (arguments.Count == spans.Count) yield return new Site(call, arguments);
        }
    }

    protected override void Rewrite(RewriteContext context, CilMethodBody body, Site site)
    {
        List<CilInstruction> copiedBack = [];
        foreach (var argument in site.Arguments)
        {
            // An array converted only for this call is passed directly and receives the host's writes.
            if (argument.Converted)
            {
                argument.Producer.Become(CilOpCodes.Nop, null);
                continue;
            }

            var held = body.Declare(new CilLocalVariable(argument.Span));
            List<CilInstruction> copied =
            [
                new(CilOpCodes.Stloc, held),
                new(CilOpCodes.Ldloca, held),
                new(CilOpCodes.Call, Member(context.Module, argument.Span, "ToArray", OpenArray()))
            ];

            if (argument.Span.IsSpan())
            {
                var element = argument.Span.TypeArguments[0];
                var array = body.Declare(new CilLocalVariable(new SzArrayTypeSignature(element)));
                copied.AddRange([new(CilOpCodes.Dup), new(CilOpCodes.Stloc, array)]);
                copiedBack.AddRange(CopyBack(context.Module, body, argument.Span, array, held));
            }

            body.Instructions.InsertRange(body.Instructions.IndexOf(argument.Producer) + 1, copied);
        }

        body.Instructions.InsertRange(body.Instructions.IndexOf(site.Call) + 1, copiedBack);
    }

    protected override void Finish(CilMethodBody body)
    {
        body.SizeBranches();
    }

    // `new Span<T>(array).CopyTo(span)` after the call.
    private static CilInstruction[] CopyBack(ModuleDefinition module, CilMethodBody body,
        GenericInstanceTypeSignature span, CilLocalVariable array, CilLocalVariable held)
    {
        var written = body.Declare(new CilLocalVariable(span));
        var item = new GenericParameterSignature(GenericParameterType.Type, 0);
        var copyTo = Member(module, span, "CopyTo", null,
            new GenericInstanceTypeSignature(span.GenericType, true, [item]));

        return
        [
            new CilInstruction(CilOpCodes.Ldloc, array),
            new CilInstruction(CilOpCodes.Newobj, Member(module, span, ".ctor", null, OpenArray())),
            new CilInstruction(CilOpCodes.Stloc, written),
            new CilInstruction(CilOpCodes.Ldloca, written),
            new CilInstruction(CilOpCodes.Ldloc, held),
            new CilInstruction(CilOpCodes.Call, copyTo)
        ];
    }

    // Members that return a span are skipped.
    private static List<(int Position, GenericInstanceTypeSignature Span)> SpansTaken(CilInstruction instruction)
    {
        if (instruction.OpCode.Code is not (CilCode.Call or CilCode.Callvirt or CilCode.Newobj)
            || instruction.Operand is not IMethodDescriptor { Signature: { } signature } callee
            || OwnDefinitions.FindMethod(callee) is not null
            || (callee.DeclaringType is TypeSpecification { Signature: { } owner }
                && (owner.IsSpan() || owner.IsReadOnlySpan())))
            return [];

        var context = GenericContext.FromMethod(callee);
        var returned = signature.ReturnType.InstantiateGenericTypes(context);
        if (returned.IsSpan() || returned.IsReadOnlySpan()) return [];

        List<(int, GenericInstanceTypeSignature)> spans = [];
        for (var position = 0; position < signature.ParameterTypes.Count; position++)
            if (signature.ParameterTypes[position].InstantiateGenericTypes(context) is GenericInstanceTypeSignature span
                && (span.IsSpan() || span.IsReadOnlySpan()))
                spans.Add((position, span));

        return spans;
    }

    private static bool IsArrayConversion(LiftedBody body, CilInstruction producer, CilInstruction call)
    {
        return producer is { OpCode.Code: CilCode.Call, Operand: IMethodDescriptor { Name.Value: "op_Implicit" } made }
               && made.Signature?.ParameterTypes is [SzArrayTypeSignature]
               && body.Stack.Consumers(producer) is [{ Instruction: var only }]
               && only == call;
    }

    private static MemberReference Member(ModuleDefinition module, GenericInstanceTypeSignature span, string name,
        TypeSignature? returned, params TypeSignature[] parameters)
    {
        return new MemberReference(new TypeSpecification(span), name,
            MethodSignature.CreateInstance(returned ?? module.CorLibTypeFactory.Void, parameters));
    }

    private static SzArrayTypeSignature OpenArray()
    {
        return new SzArrayTypeSignature(new GenericParameterSignature(GenericParameterType.Type, 0));
    }

    internal sealed record Site(CilInstruction Call, IReadOnlyList<Argument> Arguments);

    internal sealed record Argument(CilInstruction Producer, GenericInstanceTypeSignature Span, bool Converted);
}
