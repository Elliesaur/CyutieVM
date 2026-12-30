using System.Globalization;
using System.Text;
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

/// <summary>
///     Concatenates a constant composite format with its arguments when every item is a plain index and every argument
///     is a string or null.
/// </summary>
internal sealed class FormatConcatRewrite : SiteRewrite<FormatConcatRewrite.Site>
{
    private static readonly CaptureGroup<CilInstruction> Provider = new("provider");
    private static readonly CaptureGroup<CilInstruction> FormatText = new("format");
    private static readonly CaptureGroup<CilInstruction> Made = new("made");
    private static readonly CaptureGroup<CilInstruction> Length = new("length");
    protected override bool MayHold(RewriteContext context, CilMethodBody body)
    {
        return body.Instructions.Any(IsFormat);
    }

    protected override IEnumerable<Site> Sites(RewriteContext context, LiftedBody body)
    {
        var shape = Shape(body);

        return body.Body.Instructions.Where(IsFormat).Select(call => SiteOf(body, shape, call)).OfType<Site>();
    }

    // The store instructions are reused for the locals to keep branches to them valid.
    protected override void Rewrite(RewriteContext context, CilMethodBody body, Site site)
    {
        var module = context.Module;
        var corlib = module.CorLibTypeFactory;
        var parts = new CilLocalVariable[site.Elements.Count];
        for (var element = 0; element < parts.Length; element++)
        {
            parts[element] = body.Declare(new CilLocalVariable(corlib.String));
            var (copy, index, store) = site.Elements[element];
            copy.Become(CilOpCodes.Nop, null);
            index.Become(CilOpCodes.Nop, null);
            store.Become(CilOpCodes.Stloc, parts[element]);
        }

        foreach (var gone in new[] { site.Provider, site.Format, site.Length, site.Made })
            gone?.Become(CilOpCodes.Nop, null);

        var text = Concatenation(corlib, site.Pieces, parts);
        site.Call.Become(text[0].OpCode, text[0].Operand);
        body.Instructions.InsertRange(body.Instructions.IndexOf(site.Call) + 1, text.Skip(1));
    }

    // A string.Format call with a constant format over an object array made in place. A provider must be null.
    private static Pattern<Expression<CilInstruction>> Shape(LiftedBody view)
    {
        var format = view.Made(ExpressionPattern
            .Instruction(new CilInstructionPattern(operand => operand is string, CilCode.Ldstr))
            .CaptureInstruction(FormatText));
        var values = view.Made(ExpressionPattern
            .Instruction(new CilInstructionPattern(
                operand => operand is ITypeDefOrRef element && element.IsTypeOf("System", "Object"), CilCode.Newarr))
            .WithArguments(view.Made(ExpressionPattern.Instruction(CilInstructionPattern.Int32Constant)
                .CaptureInstruction(Length)))
            .CaptureInstruction(Made));
        var noProvider = view.Made(ExpressionPattern
            .Instruction(new CilInstructionPattern(null, CilCode.Ldnull))
            .CaptureInstruction(Provider));
        var call = new CilInstructionPattern(null, CilCode.Call);

        return ExpressionPattern.Instruction(call).WithArguments(format, values)
               | ExpressionPattern.Instruction(call).WithArguments(noProvider, format, values);
    }

    private static Site? SiteOf(LiftedBody view, Pattern<Expression<CilInstruction>> shape, CilInstruction call)
    {
        if (view.ExpressionOf(call) is not { } formatting || shape.Match(formatting) is not { IsSuccess: true } match)
            return null;

        var formatString = match.GetCaptures(FormatText)[0];
        var made = match.GetCaptures(Made)[0];
        var length = match.GetCaptures(Length)[0];
        var count = length.GetLdcI4Constant();
        if (Pieces((string)formatString.Operand!, count) is not { } pieces
            || Elements(view.Stack, made, count) is not { } elements)
            return null;

        var provider = match.GetCaptures(Provider).FirstOrDefault();
        var code = view.Body.Instructions;
        var after = elements.Count == 0 ? made : elements[^1].Store;

        return code[code.IndexOf(after) + 1] == call
            ? new Site(call, provider, formatString, length, made, elements, pieces)
            : null;
    }

    // Reads an array that is filled in place and in order with a string or nothing per element.
    private static List<Element>? Elements(StackProducers stack, CilInstruction made, int length)
    {
        var code = stack.Body.Instructions;
        List<Element> elements = [];
        var at = code.IndexOf(made) + 1;
        for (var element = 0; element < length; element++)
        {
            var copy = code[at];
            var index = code[at + 1];
            if (copy.OpCode.Code != CilCode.Dup
                || !index.IsLdcI4() || index.GetLdcI4Constant() != element
                || stack.Consumers(index) is not [{ Instruction: { OpCode.Code: CilCode.Stelem_Ref } store }]
                || stack.Producers(store, 0) is not { Count: > 0 } values
                || !values.All(IsText))
                return null;

            elements.Add(new Element(copy, index, store));
            at = code.IndexOf(store) + 1;
        }

        return elements;
    }

    // A format that opens with an item starts from an empty string. A lone null argument then gives an empty string as
    // formatting would.
    private static List<CilInstruction> Concatenation(
        CorLibTypeFactory corlib, List<Piece> pieces, CilLocalVariable[] parts)
    {
        var concat = new MemberReference(corlib.String.Type, "Concat",
            MethodSignature.CreateStatic(corlib.String, [corlib.String, corlib.String]));
        List<CilInstruction> text = [];
        if (pieces is not [{ Literal: not null }, ..]) text.Add(new CilInstruction(CilOpCodes.Ldstr, string.Empty));

        foreach (var piece in pieces)
        {
            text.Add(piece.Index is { } index
                ? new CilInstruction(CilOpCodes.Ldloc, parts[index])
                : new CilInstruction(CilOpCodes.Ldstr, piece.Literal));
            if (text.Count > 1) text.Add(new CilInstruction(CilOpCodes.Call, concat));
        }

        return text;
    }

    // Returns the literal text and plain items of a format. Returns null if an item is out of range or has an alignment
    // or format specifier.
    private static List<Piece>? Pieces(string format, int count)
    {
        List<Piece> pieces = [];
        var literal = new StringBuilder();
        for (var at = 0; at < format.Length; at++)
        {
            var character = format[at];
            if (character is '{' or '}' && at + 1 < format.Length && format[at + 1] == character)
            {
                literal.Append(character);
                at++;
                continue;
            }

            if (character == '}') return null;
            if (character != '{')
            {
                literal.Append(character);
                continue;
            }

            var end = format.IndexOf('}', at);
            if (end < 0
                || !int.TryParse(format.AsSpan(at + 1, end - at - 1), NumberStyles.None, CultureInfo.InvariantCulture,
                    out var index)
                || index >= count)
                return null;

            if (literal.Length > 0) pieces.Add(new Piece(literal.ToString(), null));
            literal.Clear();
            pieces.Add(new Piece(null, index));
            at = end;
        }

        if (literal.Length > 0) pieces.Add(new Piece(literal.ToString(), null));

        return pieces;
    }

    private static bool IsText(CilInstruction producer)
    {
        return producer.OpCode.Code is CilCode.Ldnull or CilCode.Ldstr
               || (producer.OpCode.Code is CilCode.Call or CilCode.Callvirt
                   && producer.Operand is IMethodDescriptor { Signature.ReturnType: { } returned }
                   && returned.IsTypeOf("System", "String"));
    }

    private static bool IsFormat(CilInstruction instruction)
    {
        return instruction is { OpCode.Code: CilCode.Call, Operand: MemberReference { Name.Value: "Format" } callee }
               && callee.DeclaringType?.IsTypeOf("System", "String") == true
               && callee.Signature is MethodSignature { ParameterTypes: var parameters }
               && parameters is [.., { } format, SzArrayTypeSignature { BaseType: var element }]
               && format.IsTypeOf("System", "String")
               && element.IsTypeOf("System", "Object")
               && (parameters.Count == 2
                   || (parameters.Count == 3 && parameters[0].IsTypeOf("System", "IFormatProvider")));
    }

    internal sealed record Piece(string? Literal, int? Index);

    internal sealed record Element(CilInstruction Copy, CilInstruction Index, CilInstruction Store);

    internal sealed record Site(
        CilInstruction Call, CilInstruction? Provider, CilInstruction Format, CilInstruction Length,
        CilInstruction Made, List<Element> Elements, List<Piece> Pieces);
}
