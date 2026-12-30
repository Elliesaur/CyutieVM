using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Collections;
using AsmResolver.PE.DotNet.Cil;
using Echo.Ast;

namespace CyutieVM.Core.Front.Structs;

// A method with a field chain that cannot be followed keeps its CLR body.
internal static partial class StructFieldAccess
{
    /// <summary>
    ///     Determines whether <paramref name="receiver" /> is an <c>ldloca</c> for a field write or an <c>ldloc</c> for
    ///     a field read of a real <see cref="CilLocalVariable" />.
    /// </summary>
    public static bool TryReceiverLocal(
        Expression<CilInstruction> receiver, bool requireAddress, out CilLocalVariable? local)
    {
        local = null;
        if (receiver is not InstructionExpression<CilInstruction> receiverExpr) return false;

        var instruction = receiverExpr.Instruction;
        var matches = requireAddress
            ? instruction.OpCode.Code is CilCode.Ldloca or CilCode.Ldloca_S
            : instruction.IsLdloc();
        if (!matches) return false;

        if (instruction.Operand is not CilLocalVariable candidate) return false;
        local = candidate;
        return true;
    }

    public static bool TryResolveNamedLeaf(
        StructShape rootShape, IReadOnlyList<string> pathPrefix, string leafName,
        out StructField? leaf, out string dottedPath, out int offset)
    {
        leaf = null;
        dottedPath = "";
        offset = 0;
        if (!StepInto(rootShape, pathPrefix, out var current, out var parts, out var cumulativeOffset))
            return false;

        if (current.Fields.FirstOrDefault(f => f.Name == leafName) is not { } named) return false;

        parts.Add(named.Name);
        leaf = named;
        dottedPath = string.Join('.', parts);
        offset = cumulativeOffset + named.Offset;
        return true;
    }

    private static bool StepInto(
        StructShape rootShape, IReadOnlyList<string> pathPrefix,
        out StructShape current, out List<string> parts, out int cumulativeOffset)
    {
        current = rootShape;
        parts = new List<string>(pathPrefix.Count + 1);
        cumulativeOffset = 0;
        foreach (var name in pathPrefix)
        {
            var step = current.Fields.FirstOrDefault(f => f.Nested is not null && f.Name == name);
            if (step is null) return false;
            // This must match the name LeafFields writes for the same step.
            parts.Add(CellKeyOf(current, step));
            cumulativeOffset += step.Offset;
            current = step.Nested!;
        }

        return true;
    }

    public static bool TryResolveLeafField(
        StructShape rootShape, IReadOnlyList<string> pathPrefix, CilInstruction leafIns,
        out StructField? leafField, out string dottedPath, out int offset)
    {
        leafField = null;
        dottedPath = "";
        offset = 0;
        if (!StepInto(rootShape, pathPrefix, out var current, out var parts, out var cumulativeOffset))
            return false;

        if (FieldOf(current, leafIns) is not { } leaf) return false;
        // The cell's name makes reads and writes of either union field resolve to one binding.
        parts.Add(CellKeyOf(current, leaf));
        leafField = leaf;
        dottedPath = string.Join('.', parts);
        offset = cumulativeOffset + leaf.Offset;
        return true;
    }

    public static bool TryResolveNestedField(
        StructShape rootShape, IReadOnlyList<string> pathPrefix, CilInstruction ins,
        out StructField? nestedField, out string dottedPath, out int offset)
    {
        nestedField = null;
        dottedPath = "";
        offset = 0;
        if (!StepInto(rootShape, pathPrefix, out var current, out var parts, out var cumulativeOffset))
            return false;

        if (AnyFieldOf(current, ins) is not { Nested: not null } field) return false;

        parts.Add(CellKeyOf(current, field));
        nestedField = field;
        dottedPath = string.Join('.', parts);
        offset = cumulativeOffset + field.Offset;
        return true;
    }

    /// <summary>
    ///     Walks field projections down to a receiver local or parameter and collects the field names outermost first.
    /// </summary>
    public static bool TryReceiverChain(
        Expression<CilInstruction> receiver, bool requireAddress, out object? root, out List<string> path)
    {
        path = [];
        if (TryReceiverLocal(receiver, requireAddress, out var local))
        {
            root = local;
            return true;
        }

        if (TryReceiverParameter(receiver, requireAddress, out var parameter))
        {
            root = parameter;
            return true;
        }

        var chainCode = requireAddress ? CilCode.Ldflda : CilCode.Ldfld;
        if (receiver is InstructionExpression<CilInstruction> { Instruction.OpCode.Code: var code } chainExpr
            && code == chainCode
            && chainExpr.Arguments.Count == 1
            && chainExpr.Instruction.Operand is IFieldDescriptor fieldDesc
            && TryReceiverChain(chainExpr.Arguments[0], requireAddress, out root, out path))
        {
            path.Add(fieldDesc.Name!.ToString());
            return true;
        }

        root = null;
        path = [];
        return false;
    }

    /// <summary>
    ///     Determines whether <paramref name="receiver" /> is an <c>ldarga</c> for a field write or an <c>ldarg</c> for
    ///     a field read of a real <see cref="Parameter" />.
    /// </summary>
    public static bool TryReceiverParameter(
        Expression<CilInstruction> receiver, bool requireAddress, out Parameter? parameter)
    {
        parameter = null;
        if (receiver is not InstructionExpression<CilInstruction> receiverExpr) return false;

        var instruction = receiverExpr.Instruction;
        var matches = requireAddress
            ? instruction.OpCode.Code is CilCode.Ldarga or CilCode.Ldarga_S
            : instruction.IsLdarg();
        if (!matches) return false;

        if (instruction.Operand is not Parameter candidate) return false;
        parameter = candidate;
        return true;
    }
}
