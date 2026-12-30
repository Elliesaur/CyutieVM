using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Compile.Calls;
using CyutieVM.Core.EGraph;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Front.Reflection;
using Echo.Ast;
using Echo.Code;

namespace CyutieVM.Core.Select.Lowering;

// A service reads registers and never memory. The elements of a params array are passed for the host to build it.
internal sealed partial class BlockLowerer
{
    private void OpenHostArray(AssignmentStatement<CilInstruction> assignment, EClassId array)
    {
        if (!HostArrayArgument.TryConstruction(assignment.Expression, out _, out var elementType, out var length))
            return;

        var pending = new PendingHostArray(elementType!, length);
        BindSlots(pending, assignment);
        _hostArrays[array] = pending;
    }

    private void ExtendHostArray(AssignmentStatement<CilInstruction> assignment, EClassId value)
    {
        if (!HostArrayArgument.TryDuplicate(assignment.Expression, out _)) return;
        if (!_hostArrays.TryGetValue(value, out var pending)) return;

        pending.Claim();
        BindSlots(pending, assignment);
    }

    private void NoteHostArraySite(InstructionExpression<CilInstruction> e, EClassId[] args)
    {
        _hostArrayCallSite = e;

        if (args.Length != 3) return;
        if (!HostArrayArgument.TryElementStore(e, out _, out var index)) return;
        if (!_hostArrays.TryGetValue(args[0], out var pending)) return;

        pending.Claim();
        if (!pending.TryRecord(index, args[2])) pending.Disqualify();
    }

    private void RecordHostArrayLiteral(IVariable slot, EClassId array, IReadOnlyList<EClassId> elements)
    {
        if (!_hostArrays.TryGetValue(array, out var pending)) return;

        pending.Claim();
        if (!pending.Contains(slot))
        {
            pending.Disqualify();
            return;
        }

        for (var i = 0; i < elements.Count; i++)
            if (!pending.TryRecord(i, elements[i]))
                pending.Disqualify();
    }

    private void MarshalHostArrays(ExternalCallInfo info, EClassId[] args)
    {
        if (_hostArrays.Count == 0) return;
        if (_hostArrayCallSite is not { } call || call.Arguments.Count != args.Length) return;

        var parameterNames = info.Reference.ParameterTypeNames;
        var firstParameter = info.IsInstanceMethod ? 1 : 0;

        for (var i = 0; i < parameterNames.Count; i++)
        {
            if (!parameterNames[i].EndsWith("[]", StringComparison.Ordinal)) continue;

            var operand = firstParameter + i;
            if (operand >= args.Length) continue;

            var allocation = args[operand];
            if (!_hostArrays.TryGetValue(allocation, out var pending)) continue;

            _hostArrays.Remove(allocation);
            if (call.Arguments[operand] is not VariableExpression<CilInstruction> named
                || !pending.Contains(named.Variable))
                continue;

            pending.Claim();
            if (!pending.IsSole) continue;
            var elements = pending.Elements();
            if (!HostArrayArgument.IsPassedAsNumber(pending.ElementType)
                && !_core.AreAllHandles(elements))
                continue;

            if (!MetadataFacts.TryHostTypeIndex(
                    pending.ElementType, _core.Externals, out var typeIndex, out _))
                continue;

            args[operand] = _core.EmitHostArray(typeIndex, elements);
        }
    }

    private void BindSlots(PendingHostArray pending, AssignmentStatement<CilInstruction> assignment)
    {
        foreach (var variable in assignment.Variables)
        {
            pending.Bind(variable, _slotReads.TryGetValue(variable, out var reads) ? reads : 0);
        }
    }
}
