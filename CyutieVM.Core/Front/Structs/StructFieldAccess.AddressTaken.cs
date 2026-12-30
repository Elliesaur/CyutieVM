using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Collections;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Front.ControlFlow;
using Echo.Ast;

namespace CyutieVM.Core.Front.Structs;

// A struct nothing takes the address of can live in registers with one field per register.
internal static partial class StructFieldAccess
{
    private static bool TryNestedFieldAddressRoot(Expression<CilInstruction> expr, out CilInstruction? root)
    {
        if (expr is InstructionExpression<CilInstruction>
            {
                Instruction.OpCode.Code: CilCode.Ldloca or CilCode.Ldloca_S or CilCode.Ldarga or CilCode.Ldarga_S
            } baseExpr)
        {
            root = baseExpr.Instruction;
            return true;
        }

        if (expr is InstructionExpression<CilInstruction> { Instruction.OpCode.Code: CilCode.Ldflda } fldaExpr
            && fldaExpr.Arguments.Count == 1
            && TryNestedFieldAddressRoot(fldaExpr.Arguments[0], out root))
            return true;
        root = null;
        return false;
    }

    /// <summary>Matches the address shape csc emits for a compound assignment to a field.</summary>
    public static bool TryFieldAddressDup(
        Expression<CilInstruction> expression,
        out CilInstruction? ldfldaInstruction,
        out CilLocalVariable? local,
        out Parameter? parameter)
    {
        ldfldaInstruction = null;
        local = null;
        parameter = null;

        if (DuppedFieldAddress(expression) is not { } ldfldaExpr) return false;

        if (TryReceiverLocal(ldfldaExpr.Arguments[0], true, out local)
            || TryReceiverParameter(ldfldaExpr.Arguments[0], true, out parameter))
        {
            ldfldaInstruction = ldfldaExpr.Instruction;
            return true;
        }

        // A byref struct parameter's field address is computed over a plain ldarg. The ByRefStructTypeOf check keeps
        // ordinary parameters out.
        if (TryReceiverParameter(ldfldaExpr.Arguments[0], false, out parameter)
            && ByRefStructTypeOf(parameter!.ParameterType) is not null)
        {
            ldfldaInstruction = ldfldaExpr.Instruction;
            return true;
        }

        parameter = null;
        return false;
    }

    /// <summary>Returns the struct locals and by value parameters that must be memory backed.</summary>
    public static IReadOnlySet<object> ComputeMemoryBackedStructs(IEnumerable<Block> blocks)
    {
        var safe = new HashSet<CilInstruction>();
        var occurrences = new List<(CilInstruction Instruction, object Receiver)>();
        // Scalarized struct fields cannot cross blocks. A receiver used in several blocks gets a real frame region.
        var touchedBlocks = new Dictionary<object, HashSet<Block>>();

        foreach (var block in blocks)
        {
            foreach (var stmt in block.Statements)
                WalkStatementForAddressTaken(stmt, safe, occurrences);
            CollectBlockTouches(block, touchedBlocks);
        }

        var escaping = new HashSet<object>();
        foreach (var (instruction, receiver) in occurrences)
            if (!safe.Contains(instruction))
                escaping.Add(receiver);
        foreach (var (receiver, touched) in touchedBlocks)
            if (touched.Count > 1)
                escaping.Add(receiver);

        // A union struct is always memory backed because scalarizing gives two names over one cell independent slots.
        // The consumer resolves receivers with StructTypeOf alone.
        var overlapping = new Dictionary<TypeDefinition, bool>();
        foreach (var receiver in touchedBlocks.Keys)
            if (StructTypeOfBoundReceiver(receiver) is { } structType && HasOverlap(structType, overlapping))
                escaping.Add(receiver);

        return escaping;
    }

    private static void CollectBlockTouches(Block block, Dictionary<object, HashSet<Block>> touchedBlocks)
    {
        foreach (var stmt in block.Statements)
        foreach (var node in stmt.GetAllNodes())
        {
            if (node is not InstructionExpression<CilInstruction> { Instruction: var ins }) continue;

            var code = ins.OpCode.Code;
            object? receiver = null;
            if ((ins.IsLdloc() || ins.IsStloc() || code is CilCode.Ldloca or CilCode.Ldloca_S)
                && ins.Operand is CilLocalVariable loc && IsShapedSlotType(loc.VariableType))
                receiver = loc;
            else if ((ins.IsLdarg() || ins.IsStarg() || code is CilCode.Ldarga or CilCode.Ldarga_S)
                     && ins.Operand is Parameter par && IsShapedSlotType(par.ParameterType))
                receiver = par;

            if (receiver is not null)
                (touchedBlocks.TryGetValue(receiver, out var set) ? set : touchedBlocks[receiver] = []).Add(block);
        }
    }

    // A struct field's address is passed to the struct's members and makes the receiver address taken.
    private static InstructionExpression<CilInstruction>? DuppedFieldAddress(Expression<CilInstruction> expression)
    {
        return expression is InstructionExpression<CilInstruction>
               {
                   Instruction.OpCode.Code: CilCode.Dup,
                   Arguments:
                   [
                       InstructionExpression<CilInstruction>
                       {
                           Instruction:
                           {
                               OpCode.Code: CilCode.Ldflda, Operand: IFieldDescriptor { Signature: { } held }
                           },
                           Arguments.Count: 1
                       } address
                   ]
               }
               && !IsShapedSlotType(held.FieldType)
            ? address
            : null;
    }

    private static void WalkStatementForAddressTaken(
        Statement<CilInstruction> stmt, HashSet<CilInstruction> safe, List<(CilInstruction, object)> occurrences)
    {
        switch (stmt)
        {
            case AssignmentStatement<CilInstruction> a:
                // This must match TryFieldAddressDup to mark the same instruction.
                if (DuppedFieldAddress(a.Expression) is { } ldfldaExpr
                    && ldfldaExpr.Arguments is
                    [
                        InstructionExpression<CilInstruction>
                        {
                            Instruction.OpCode.Code: CilCode.Ldloca or CilCode.Ldloca_S or CilCode.Ldarga
                            or CilCode.Ldarga_S
                        } receiverExpr
                    ])
                    safe.Add(receiverExpr.Instruction);
                WalkExpressionForAddressTaken(a.Expression, safe, occurrences);
                break;
            case ExpressionStatement<CilInstruction> e:
                WalkExpressionForAddressTaken(e.Expression, safe, occurrences);
                break;
        }
    }

    private static void WalkExpressionForAddressTaken(
        Expression<CilInstruction> expr, HashSet<CilInstruction> safe, List<(CilInstruction, object)> occurrences)
    {
        if (expr is not InstructionExpression<CilInstruction> ie) return;
        var ins = ie.Instruction;

        if (ins.OpCode.Code is CilCode.Ldloca or CilCode.Ldloca_S
            && ins.Operand is CilLocalVariable loc && StructTypeOf(loc.VariableType) is not null)
            occurrences.Add((ins, loc));
        else if (ins.OpCode.Code is CilCode.Ldarga or CilCode.Ldarga_S
                 && ins.Operand is Parameter par && StructTypeOf(par.ParameterType) is not null)
            occurrences.Add((ins, par));

        // csc puts the pushed value between the address and the stfld. This reads the stfld's Arguments[0] and does not
        // rely on adjacency.
        if (ins.OpCode.Code == CilCode.Stfld && ie.Arguments.Count == 2
                                             && TryNestedFieldAddressRoot(ie.Arguments[0], out var recvIns))
            safe.Add(recvIns!);

        foreach (var arg in ie.Arguments)
            WalkExpressionForAddressTaken(arg, safe, occurrences);
    }
}
