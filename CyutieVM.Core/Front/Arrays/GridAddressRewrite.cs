using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Front.Cil.Extensions;
using CyutieVM.Core.Front.Cil.Patterns;
using CyutieVM.Core.Front.Rewriting;

namespace CyutieVM.Core.Front.Arrays;

/// <summary>
///     Rewrites compound assignments and primitive member calls on the address of a two dimensional array cell to use a
///     copy.
/// </summary>
internal sealed class GridAddressRewrite : IInputRewrite
{
    private const string AddressName = "Address";

    public void Apply(RewriteContext context)
    {
        foreach (var body in context.Module.GetAllTypes().SelectMany(type => type.Methods)
                     .Select(method => method.CilMethodBody).OfType<CilMethodBody>())
            Rewrite(body);
    }

    private static void Rewrite(CilMethodBody body)
    {
        if (!body.Instructions.Any(IsGridAddress)) return;

        // Find every site before rewriting any of them. Each rewrite leaves the other instructions as they are.
        body.Instructions.ExpandMacros();
        var stack = LiftedBody.Of(body).Stack;
        var addresses = body.Instructions.Where(IsGridAddress).ToList();
        var assigned = addresses
            .Select(call => (Call: call, Uses: ReadAndWritten(call, stack)))
            .Where(site => site.Uses is not null)
            .ToList();
        var requested = addresses.Where(call => AsksOfPrimitive(call, stack)).ToList();

        foreach (var (call, uses) in assigned)
            Rewritten(body, call, uses!.Value.Copy, uses.Value.Read, uses.Value.Written);
        foreach (var call in requested) Copied(body, call);

        body.Instructions.CalculateOffsets();
        body.Instructions.OptimizeMacros();
    }

    // Matches an address that is copied once and then read through the upper copy and written through the lower one.
    private static (CilInstruction Copy, CilInstruction Read, CilInstruction Written)? ReadAndWritten(
        CilInstruction call, StackProducers stack)
    {
        if (stack.Consumers(call) is not [{ Instruction.OpCode.Code: CilCode.Dup, Depth: 0 } copied]
            || stack.Consumers(copied.Instruction) is not [{ Depth: 0 } first, { Depth: 1 } second]
            || !IsIndirectLoad(first.Instruction) || !IsIndirectStore(second.Instruction))
            return null;

        return (copied.Instruction, first.Instruction, second.Instruction);
    }

    private static void Rewritten(
        CilMethodBody body, CilInstruction call, CilInstruction copy, CilInstruction read, CilInstruction written)
    {
        var callee = (IMethodDescriptor)call.Operand!;
        var owner = (TypeSpecification)callee.DeclaringType!;
        var grid = (ArrayTypeSignature)owner.Signature!;
        var index = body.Instructions.IndexOf(call);
        var corlib = (owner.ContextModule
                      ?? throw new InvalidOperationException("A grid's type belongs to no module.")).CorLibTypeFactory;

        var held = body.Declare(new CilLocalVariable(grid));
        var row = body.Declare(new CilLocalVariable(corlib.Int32));
        var column = body.Declare(new CilLocalVariable(corlib.Int32));
        CilInstruction[] pushes =
        [
            new(CilOpCodes.Stloc, column), new(CilOpCodes.Stloc, row), new(CilOpCodes.Stloc, held),
            new(CilOpCodes.Ldloc, held), new(CilOpCodes.Ldloc, row), new(CilOpCodes.Ldloc, column),
            new(CilOpCodes.Ldloc, held), new(CilOpCodes.Ldloc, row), new(CilOpCodes.Ldloc, column)
        ];
        body.Instructions.InsertRange(index, pushes);

        call.Operand = new MemberReference(owner, "Get",
            MethodSignature.CreateInstance(grid.BaseType, [corlib.Int32, corlib.Int32]));
        copy.Become(CilOpCodes.Nop, null);
        read.Become(CilOpCodes.Nop, null);
        written.Become(CilOpCodes.Call, new MemberReference(owner, "Set",
            MethodSignature.CreateInstance(corlib.Void, [corlib.Int32, corlib.Int32, grid.BaseType])));
    }

    // A primitive's own members never write the value they are called on. A copy of the cell works for them.
    private static bool AsksOfPrimitive(CilInstruction call, StackProducers stack)
    {
        var element = ((ArrayTypeSignature)((TypeSpecification)((IMethodDescriptor)call.Operand!).DeclaringType!)
            .Signature!).BaseType;

        return element is CorLibTypeSignature { IsValueType: true }
               && stack.Consumers(call) is [{ Instruction: { OpCode.Code: CilCode.Call } consumer } use]
               && consumer.Operand is IMethodDescriptor { Signature: { HasThis: true } requested }
               && use.Depth == requested.ParameterTypes.Count;
    }

    private static void Copied(CilMethodBody body, CilInstruction call)
    {
        var callee = (IMethodDescriptor)call.Operand!;
        var owner = (TypeSpecification)callee.DeclaringType!;
        var grid = (ArrayTypeSignature)owner.Signature!;
        var corlib = (owner.ContextModule
                      ?? throw new InvalidOperationException("A grid's type belongs to no module.")).CorLibTypeFactory;

        var cell = body.Declare(new CilLocalVariable(grid.BaseType));
        call.Operand = new MemberReference(owner, "Get",
            MethodSignature.CreateInstance(grid.BaseType, [corlib.Int32, corlib.Int32]));
        var index = body.Instructions.IndexOf(call);
        body.Instructions.InsertRange(index + 1,
            [new CilInstruction(CilOpCodes.Stloc, cell), new CilInstruction(CilOpCodes.Ldloca, cell)]);
    }

    private static bool IsGridAddress(CilInstruction instruction)
    {
        return instruction is
               {
                   OpCode.Code: CilCode.Call,
                   Operand: IMethodDescriptor { Name.Value: AddressName, DeclaringType: TypeSpecification owner }
               }
               && RectangularArrays.IsGrid(owner.Signature);
    }

    private static bool IsIndirectLoad(CilInstruction instruction)
    {
        return instruction.OpCode.Code is CilCode.Ldobj or CilCode.Ldind_I or CilCode.Ldind_I1 or CilCode.Ldind_I2
            or CilCode.Ldind_I4 or CilCode.Ldind_I8 or CilCode.Ldind_U1 or CilCode.Ldind_U2 or CilCode.Ldind_U4
            or CilCode.Ldind_R4 or CilCode.Ldind_R8 or CilCode.Ldind_Ref;
    }

    private static bool IsIndirectStore(CilInstruction instruction)
    {
        return instruction.OpCode.Code is CilCode.Stobj or CilCode.Stind_I or CilCode.Stind_I1 or CilCode.Stind_I2
            or CilCode.Stind_I4 or CilCode.Stind_I8 or CilCode.Stind_R4 or CilCode.Stind_R8 or CilCode.Stind_Ref;
    }
}
