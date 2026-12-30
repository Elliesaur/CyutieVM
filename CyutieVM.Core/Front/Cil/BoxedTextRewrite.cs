using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Cil.Extensions;
using CyutieVM.Core.Front.Cil.Patterns;
using CyutieVM.Core.Front.Rewriting;
using Echo.Ast;
using Echo.Ast.Patterns;

namespace CyutieVM.Core.Front.Cil;

/// <summary>Replaces a box that a host call only writes or formats by default with the value's text.</summary>
internal sealed class BoxedTextRewrite : SiteRewrite<(CilInstruction Call, CilInstruction Box, bool Retargeted)>
{
    private static readonly CaptureGroup<CilInstruction> Boxed = new("boxed");
    private static readonly CaptureGroup<CilInstruction> Format = new("format");

    // Host members that take a format and one to three objects.
    private static readonly (string Namespace, string Type, string Member)[] Composite =
    [
        ("System", "String", "Format"), ("System", "Console", "Write"), ("System", "Console", "WriteLine"),
        ("System.IO", "TextWriter", "Write"), ("System.IO", "TextWriter", "WriteLine"),
        ("System.Text", "StringBuilder", "AppendFormat")
    ];

    protected override bool MayHold(RewriteContext context, CilMethodBody body)
    {
        return body.Instructions.Any(BoxOperandRewrite.IsOwnValueBox);
    }

    // Matches a box passed to a text member or to a composite format that applies no format specifier to it.
    protected override IEnumerable<(CilInstruction Call, CilInstruction Box, bool Retargeted)> Sites(
        RewriteContext context, LiftedBody body)
    {
        var box = body.Made(ExpressionPattern
            .Instruction(new CilInstructionPattern(operand => operand is TypeDefinition { IsValueType: true },
                CilCode.Box))
            .WithAnyArguments()
            .CaptureInstruction(Boxed));
        var format = body.Made(ExpressionPattern
            .Instruction(new CilInstructionPattern(operand => operand is string, CilCode.Ldstr))
            .CaptureInstruction(Format));

        foreach (var call in body.Body.Instructions)
        {
            if (call is not { OpCode.Code: CilCode.Call or CilCode.Callvirt, Operand: IMethodDescriptor callee })
                continue;

            if (OwnObjectTextRewrite.IsTextOnly(callee))
            {
                if (TextBox(body, box, call, 0) is { } boxing) yield return (call, boxing, true);
                continue;
            }

            if (ObjectsFormatted(callee) is not { } objects
                || body.Match(format, call, objects) is not { IsSuccess: true } formatted
                || Specified((string)formatted.GetCaptures(Format)[0].Operand!) is not { } specified)
                continue;

            for (var at = 0; at < objects; at++)
                if (!specified.Contains(at) && TextBox(body, box, call, objects - 1 - at) is { } boxing)
                    yield return (call, boxing, false);
        }
    }

    // A struct's text method is called directly and an enum's through a constrained call. A member that only writes
    // text is retargeted to its string overload.
    protected override void Rewrite(
        RewriteContext context, CilMethodBody body, (CilInstruction Call, CilInstruction Box, bool Retargeted) site)
    {
        var (module, call, box, retargeted) = (context.Module, site.Call, site.Box, site.Retargeted);
        var corlib = module.CorLibTypeFactory;
        var callee = (IMethodDescriptor)call.Operand!;
        var type = (TypeDefinition)box.Operand!;

        var held = body.Declare(new CilLocalVariable(type.ToTypeSignature(true)));
        CilInstruction[] text = type.IsEnum
            ?
            [
                new CilInstruction(CilOpCodes.Constrained, type),
                new CilInstruction(CilOpCodes.Callvirt,
                    new MemberReference(corlib.Object.Type, "ToString", MethodSignature.CreateInstance(corlib.String)))
            ]
            : [new CilInstruction(CilOpCodes.Call, type.Methods.First(OwnObjectTextRewrite.IsOwnText))];

        // The box instruction is reused for the store to keep branches to it valid.
        box.Become(CilOpCodes.Stloc, held);
        body.Instructions.InsertRange(body.Instructions.IndexOf(box) + 1,
            [new CilInstruction(CilOpCodes.Ldloca, held), .. text]);

        // A format accepts the text as its object because a string formats as itself.
        if (!retargeted) return;

        call.Operand = new MemberReference(callee.DeclaringType as IMemberRefParent, callee.Name,
            new MethodSignature(callee.Signature!.Attributes, callee.Signature.ReturnType, [corlib.String]));
    }

    // A box is only rewritten if it was made for this one site.
    private static CilInstruction? TextBox(
        LiftedBody body, Pattern<Expression<CilInstruction>> box, CilInstruction call, int depth)
    {
        if (body.Match(box, call, depth) is not { IsSuccess: true } match) return null;

        var producer = match.GetCaptures(Boxed)[0];

        return body.Stack.Consumers(producer) is [_] && HasText((TypeDefinition)producer.Operand!) ? producer : null;
    }

    /// <summary>Determines whether a box is only written as text by the call that takes it.</summary>
    internal static bool IsTextOnlyBox(StackProducers stack, CilInstruction box)
    {
        if (stack.Consumers(box) is not [{ Instruction: var call, Depth: var depth }]
            || call is not { OpCode.Code: CilCode.Call or CilCode.Callvirt, Operand: IMethodDescriptor callee })
            return false;

        if (OwnObjectTextRewrite.IsTextOnly(callee)) return depth == 0;

        return ObjectsFormatted(callee) is { } objects
               && depth < objects
               && stack.Find(call, objects) is { OpCode.Code: CilCode.Ldstr, Operand: string format }
               && Specified(format) is { } specified
               && !specified.Contains(objects - 1 - depth);
    }

    private static int? ObjectsFormatted(IMethodDescriptor callee)
    {
        if (callee.Signature?.ParameterTypes is not { Count: >= 2 and <= 4 } parameters
            || !parameters[0].IsTypeOf("System", "String")
            || !parameters.Skip(1).All(one => one.IsTypeOf("System", "Object"))
            || callee.DeclaringType is not { } owner
            || !Composite.Any(one => owner.IsTypeOf(one.Namespace, one.Type) && callee.Name == one.Member))
            return null;

        return parameters.Count - 1;
    }

    // The indices of the objects that have their own format specifier. Null when the format cannot be read.
    private static HashSet<int>? Specified(string format)
    {
        HashSet<int> specified = [];
        for (var at = 0; at < format.Length; at++)
        {
            if (format[at] == '}' && at + 1 < format.Length && format[at + 1] == '}') at++;
            if (format[at] != '{') continue;
            if (at + 1 < format.Length && format[at + 1] == '{')
            {
                at++;
                continue;
            }

            var end = format.IndexOf('}', at);
            if (end < 0) return null;

            var item = format[(at + 1)..end];
            var colon = item.IndexOf(':');
            var comma = item.IndexOf(',');
            var digits = item[..(comma >= 0 ? comma : colon >= 0 ? colon : item.Length)].Trim();
            if (!int.TryParse(digits, out var index)) return null;
            if (colon >= 0) specified.Add(index);
            at = end;
        }

        return specified;
    }

    private static bool HasText(TypeDefinition type)
    {
        return type.IsEnum || type.Methods.Any(OwnObjectTextRewrite.IsOwnText);
    }
}
