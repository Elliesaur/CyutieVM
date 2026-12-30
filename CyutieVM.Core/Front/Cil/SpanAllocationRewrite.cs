using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Front.Cil.Extensions;
using CyutieVM.Core.Front.Cil.Patterns;
using CyutieVM.Core.Front.Metadata.Extensions;
using CyutieVM.Core.Front.Rewriting;
using Echo.Ast;
using Echo.Ast.Patterns;

namespace CyutieVM.Core.Front.Cil;

/// <summary>
///     Moves spans over stack allocations or constant data onto new arrays because the engine holds no reference into
///     memory it does not own.
/// </summary>
internal sealed class SpanAllocationRewrite : SiteRewrite<SpanAllocationRewrite.Site>
{
    private static readonly CaptureGroup<CilInstruction> Made = new("made");

    private static readonly Pattern<Expression<CilInstruction>> Allocation = ExpressionPattern
        .Instruction(new CilInstructionPattern(null, CilCode.Localloc))
        .WithAnyArguments()
        .CaptureInstruction(Made);

    private static readonly Pattern<Expression<CilInstruction>> Data = ExpressionPattern
        .Instruction(new CilInstructionPattern(operand => operand is FieldDefinition { HasFieldRva: true },
            CilCode.Ldsflda))
        .CaptureInstruction(Made);

    private static readonly Pattern<Expression<CilInstruction>> Token = ExpressionPattern
        .Instruction(new CilInstructionPattern(operand => operand is FieldDefinition, CilCode.Ldtoken))
        .CaptureInstruction(Made);

    private static readonly Pattern<Expression<CilInstruction>> Count = ExpressionPattern
        .Instruction(CilInstructionPattern.Int32Constant)
        .CaptureInstruction(Made);

    protected override bool MayHold(RewriteContext context, CilMethodBody body)
    {
        return body.Instructions.Any(one => IsPointerConstructor(one) || IsCreateSpan(one));
    }

    protected override IEnumerable<Site> Sites(RewriteContext context, LiftedBody body)
    {
        foreach (var instruction in body.Body.Instructions)
        {
            var site = IsPointerConstructor(instruction) ? OverPointer(body, instruction)
                : IsCreateSpan(instruction) ? OverToken(body, instruction)
                : null;
            if (site is not null) yield return site;
        }
    }

    protected override void Rewrite(RewriteContext context, CilMethodBody body, Site site)
    {
        site.Rewrite(context.Module, body);
    }

    private static Site? OverPointer(LiftedBody body, CilInstruction construction)
    {
        var span = (TypeSpecification)((IMethodDescriptor)construction.Operand!).DeclaringType!;
        if (Sole(body, Allocation, construction, 1) is { } allocation)
            return new AllocatedSite(span, allocation, construction);

        return Sole(body, Data, construction, 1) is { } data && Sole(body, Count, construction, 0) is { } count
            ? new FieldSite(span, data, count, construction)
            : null;
    }

    private static Site? OverToken(LiftedBody body, CilInstruction call)
    {
        if (Sole(body, Token, call, 0) is not { } token) return null;

        var element = ((MethodSpecification)call.Operand!).Signature!.TypeArguments[0];

        return LengthOf(element, (FieldDefinition)token.Operand!) is { } length
            ? new TokenSite(element, token, call, length)
            : null;
    }

    private static CilInstruction? Sole(
        LiftedBody body, Pattern<Expression<CilInstruction>> shape, CilInstruction consumer, int depth)
    {
        if (body.Match(shape, consumer, depth) is not { IsSuccess: true } match) return null;

        var made = match.GetCaptures(Made)[0];

        return body.Stack.Consumers(made) is [{ Instruction: var only }] && only == consumer ? made : null;
    }

    private static int? LengthOf(TypeSignature element, FieldDefinition data)
    {
        if (ElementSize(element) is not { } size
            || data.Signature?.FieldType is not TypeDefOrRefSignature
            {
                Type: TypeDefinition { ClassLayout: { } layout }
            }
            || layout.ClassSize % size != 0)
            return null;

        return (int)(layout.ClassSize / size);
    }

    private static int? ElementSize(TypeSignature element)
    {
        return element.ElementType switch
        {
            ElementType.Boolean or ElementType.I1 or ElementType.U1 => 1,
            ElementType.Char or ElementType.I2 or ElementType.U2 => 2,
            ElementType.I4 or ElementType.U4 or ElementType.R4 => 4,
            ElementType.I8 or ElementType.U8 or ElementType.R8 => 8,
            _ => null
        };
    }

    private static bool IsPointerConstructor(CilInstruction instruction)
    {
        return instruction is { OpCode.Code: CilCode.Newobj, Operand: IMethodDescriptor { Name.Value: ".ctor" } made }
               && made.Signature?.ParameterTypes is [PointerTypeSignature, _]
               && made.DeclaringType is TypeSpecification { Signature: { } span }
               && (span.IsSpan() || span.IsReadOnlySpan());
    }

    private static bool IsCreateSpan(CilInstruction instruction)
    {
        return instruction is
               {
                   OpCode.Code: CilCode.Call,
                   Operand: MethodSpecification
                   {
                       Method.Name.Value: "CreateSpan", Signature.TypeArguments.Count: 1
                   } made
               }
               && made.DeclaringType?.IsTypeOf("System.Runtime.CompilerServices", "RuntimeHelpers") == true;
    }

    internal abstract record Site
    {
        public abstract void Rewrite(ModuleDefinition module, CilMethodBody body);

        protected static MemberReference OverArray(ModuleDefinition module, ITypeDefOrRef span)
        {
            var item = new GenericParameterSignature(GenericParameterType.Type, 0);

            return new MemberReference(span, ".ctor", MethodSignature.CreateInstance(
                module.CorLibTypeFactory.Void, [new SzArrayTypeSignature(item)]));
        }

        protected static TypeSignature ElementOf(ITypeDefOrRef span)
        {
            return ((GenericInstanceTypeSignature)((TypeSpecification)span).Signature!).TypeArguments[0];
        }

        protected static CilInstruction[] Filled(ModuleDefinition module, TypeSignature element, IFieldDescriptor data)
        {
            var helpers = new TypeReference(module, module.CorLibTypeFactory.CorLibScope,
                "System.Runtime.CompilerServices", "RuntimeHelpers");
            var initialize = new MemberReference(helpers, "InitializeArray", MethodSignature.CreateStatic(
                module.CorLibTypeFactory.Void,
                [
                    new TypeReference(module, module.CorLibTypeFactory.CorLibScope, "System", "Array")
                        .ToTypeSignature(false),
                    new TypeReference(module, module.CorLibTypeFactory.CorLibScope, "System", "RuntimeFieldHandle")
                        .ToTypeSignature(true)
                ]));

            return
            [
                new CilInstruction(CilOpCodes.Newarr, element.ToTypeDefOrRef()),
                new CilInstruction(CilOpCodes.Dup),
                new CilInstruction(CilOpCodes.Ldtoken, data),
                new CilInstruction(CilOpCodes.Call, initialize)
            ];
        }
    }

    // `new Span<T>(stackalloc, count)`: the byte count is dropped and the element count sizes the array.
    private sealed record AllocatedSite(TypeSpecification Span, CilInstruction Allocation, CilInstruction Construction)
        : Site
    {
        public override void Rewrite(ModuleDefinition module, CilMethodBody body)
        {
            Allocation.Become(CilOpCodes.Pop, null);
            Construction.Become(CilOpCodes.Newarr, ElementOf(Span).ToTypeDefOrRef());
            body.Instructions.Insert(body.Instructions.IndexOf(Construction) + 1,
                new CilInstruction(CilOpCodes.Newobj, OverArray(module, Span)));
        }
    }

    // `new ReadOnlySpan<byte>(&data, count)` over a byte literal. The data may be longer than the count.
    private sealed record FieldSite(
        TypeSpecification Span, CilInstruction Data, CilInstruction Count, CilInstruction Construction) : Site
    {
        public override void Rewrite(ModuleDefinition module, CilMethodBody body)
        {
            var field = (IFieldDescriptor)Data.Operand!;
            Data.Become(CilOpCodes.Nop, null);
            body.Instructions.InsertRange(body.Instructions.IndexOf(Count) + 1, Filled(module, ElementOf(Span), field));
            Construction.Become(CilOpCodes.Newobj, OverArray(module, Span));
        }
    }

    // `RuntimeHelpers.CreateSpan<T>(ldtoken data)`.
    private sealed record TokenSite(TypeSignature Element, CilInstruction Token, CilInstruction Call, int Length)
        : Site
    {
        public override void Rewrite(ModuleDefinition module, CilMethodBody body)
        {
            var field = (IFieldDescriptor)Token.Operand!;
            Token.Become(CilOpCodes.Ldc_I4, Length);
            body.Instructions.InsertRange(body.Instructions.IndexOf(Token) + 1, Filled(module, Element, field));

            var readOnly = new TypeReference(module, module.CorLibTypeFactory.CorLibScope, "System", "ReadOnlySpan`1");
            var span = new TypeSpecification(new GenericInstanceTypeSignature(readOnly, true, [Element]));
            Call.Become(CilOpCodes.Newobj, OverArray(module, span));
        }
    }
}
