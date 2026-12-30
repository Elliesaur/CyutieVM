using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Cil.Extensions;
using CyutieVM.Core.Front.Cil.Patterns;
using CyutieVM.Core.Front.Rewriting;
using Echo.Ast.Patterns;

namespace CyutieVM.Core.Front.Cil;

/// <summary>
///     Copies a struct through an argument's address one field at a time by way of a local. A struct wider than a cell
///     can only be copied whole at a named place.
/// </summary>
internal sealed class ArgumentStructCopyRewrite : SiteRewrite<ArgumentStructCopyRewrite.Site>
{
    private static readonly CaptureGroup<CilInstruction> Address = new("address");

    protected override bool MayHold(RewriteContext context, CilMethodBody body)
    {
        return body.Instructions.Any(instruction => instruction.OpCode.Code is CilCode.Ldobj or CilCode.Stobj);
    }

    // `ldobj S` or `stobj S` on an address in an argument where S is a struct of the module with more than one field.
    protected override IEnumerable<Site> Sites(RewriteContext context, LiftedBody body)
    {
        var address = body.Made(ExpressionPattern.Instruction<CilInstruction>()
            .WithAnyArguments()
            .CaptureInstruction(Address));
        var read = ExpressionPattern.Instruction(new CilInstructionPattern(null, CilCode.Ldobj))
            .WithArguments(address);
        var written = ExpressionPattern.Instruction(new CilInstructionPattern(null, CilCode.Stobj))
            .WithArguments(address, ExpressionPattern.Any<CilInstruction>());

        foreach (var expression in body.Expressions)
        {
            var store = expression.Instruction.OpCode.Code == CilCode.Stobj;
            if ((store ? written : read).Match(expression) is not { IsSuccess: true } match
                || expression.Instruction.Operand is not TypeDefinition
                {
                    IsValueType: true, IsEnum: false, GenericParameters.Count: 0
                } type
                || type.Fields.Count(field => !field.IsStatic) < 2
                || match.GetCaptures(Address)[0] is not { } argument
                || !argument.IsLdarg())
                continue;

            yield return new Site(expression.Instruction, argument, type, store);
        }
    }

    protected override void Rewrite(RewriteContext context, CilMethodBody body, Site site)
    {
        var instructions = body.Instructions;
        var copy = body.Declare(new CilLocalVariable(site.Struct.ToTypeSignature(true)));
        var at = instructions.IndexOf(site.Access);
        if (site.Store)
        {
            site.Access.Become(CilOpCodes.Stloc, copy);
            instructions.Insert(++at, new CilInstruction(CilOpCodes.Pop));
        }
        else
        {
            site.Access.Become(CilOpCodes.Pop, null);
        }

        at++;
        foreach (var field in site.Struct.Fields.Where(field => !field.IsStatic))
        {
            if (site.Store)
            {
                instructions.Insert(at++, new CilInstruction(site.Address.OpCode, site.Address.Operand));
                instructions.Insert(at++, new CilInstruction(CilOpCodes.Ldloc, copy));
            }
            else
            {
                instructions.Insert(at++, new CilInstruction(CilOpCodes.Ldloca, copy));
                instructions.Insert(at++, new CilInstruction(site.Address.OpCode, site.Address.Operand));
            }

            instructions.Insert(at++, new CilInstruction(CilOpCodes.Ldfld, field));
            instructions.Insert(at++, new CilInstruction(CilOpCodes.Stfld, field));
        }

        if (!site.Store) instructions.Insert(at, new CilInstruction(CilOpCodes.Ldloc, copy));
    }

    protected override void Finish(CilMethodBody body)
    {
        body.SizeBranches();
    }

    internal sealed class Site
    {
        public Site(CilInstruction access, CilInstruction address, TypeDefinition @struct, bool store)
        {
            Access = access;
            Address = address;
            Struct = @struct;
            Store = store;
        }

        public CilInstruction Access { get; }

        public CilInstruction Address { get; }

        public TypeDefinition Struct { get; }

        public bool Store { get; }
    }
}
