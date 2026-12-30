using CyutieVM.Core.EGraph;
using CyutieVM.Core.Front.Ssa;
using CyutieVM.Core.Values;

namespace CyutieVM.Core.Select.Lowering;

// A block's e-graph contains only its own straight-line code. A value defined elsewhere is an opaque leaf.
internal sealed partial class BlockLowerer
{
    private EClassId Resolve(SsaValue value)
    {
        if (_resolved.TryGetValue(value, out var cached))
            return cached;

        EClassId result;
        if (_ssa.TryGetConstant(value, out var constant))
        {
            result = _core.EmitConst(constant);
        }
        else if (value.IsPhi || !ReferenceEquals(value.DefBlock, _block))
        {
            result = _core.EmitBlockInput(_nextInputIndex++);
            _inputs[value] = result;

            _core.ReferenceKinds.Record(result, ReferenceKindOf(value));

            if (ConcreteTypeOf(value) is { } typeId)
            {
                _concreteType[result] = typeId;
                if (MayBeNull(value)) _mayBeNull.Add(result);
            }
        }
        else if (value.IsEntry && value.Variable.IsParameter)
        {
            result = RecordKindOfParameter(value.Variable.Index,
                _core.EmitParam(GetFlatSlot(value.Variable.Index)));

            if (value.Variable.Index >= 0 && _method is { } method)
                result = _core.KeptAs(method.Parameters[value.Variable.Index].ParameterType, result);
        }
        else if (value.IsEntry)
        {
            result = _core.EmitConst(Value.I64(0));
        }
        else if (_versions.TryGetValue(value, out var versioned))
        {
            result = versioned;
        }
        else if (_current.TryGetValue(value.Variable, out var bound))
        {
            result = bound;
        }
        else
        {
            // This is an internal ordering bug. Do not report it as unsupported IL.
            throw new InvalidOperationException($"{value} in '{_method?.FullName ?? "an unnamed method"}' is "
                                                + "classified as this block's own assignment but was read before its defining stloc/starg ran.");
        }

        // A handler has no incoming edge and a local read in one misses the type proved on an edge.
        if (!_concreteType.ContainsKey(result) && LocalTypeOf(value) is { } localType)
            _concreteType[result] = localType;

        if (_core.ReferenceKinds.Of(result) == ReferenceKind.Unknown
            && _method is { } owner
            && ReferenceKindRule.HoldsOnlyHostObjects(owner, value.Variable))
            _core.ReferenceKinds.Record(result, ReferenceKind.Handle);

        _resolved[value] = result;
        return result;
    }

    private HashSet<SsaVariable> FaultMergedVariables()
    {
        HashSet<SsaVariable> merged = [];
        foreach (var phi in _ssa.Phis)
            if (phi.Sources.Count == 0 && !_ssa.IsDead(phi.Result) && _ssa.IsRead(phi.Result))
                merged.Add(phi.Variable);

        return merged;
    }

    private Dictionary<SsaValue, EClassId> ComputeOutputs()
    {
        var outputs = new Dictionary<SsaValue, EClassId>();
        var faultMerged = FaultMergedVariables();

        foreach (var value in _ssa.Definitions)
        {
            if (!ReferenceEquals(value.DefBlock, _block))
                continue;

            // A receiver reads a merge that no edge writes. Every definition therefore writes one home for the slot
            // even if no later block reads it.
            if (value.Kind is SsaDefKind.Assignment
                && faultMerged.Contains(value.Variable)
                && !_ssa.IsDead(value)
                && !HasNoStructValue(value))
            {
                outputs[value] = Resolve(value);
                continue;
            }
            // A disconnected finally reads this local through an edge that SSA and dead-code elimination do not see. A
            // write to it is always an output.
            if (_memoryVars.Contains(value.Variable))
            {
                // The engine initializes the cell for an entry value. Storing it again could overwrite a write this
                // block makes.
                if (value.IsEntry && !value.Variable.IsParameter && _core.Accepts.CatchReadsFrame) continue;

                if (HasNoStructValue(value)) continue;

                outputs[value] = Resolve(value);
                continue;
            }

            // The recorded uses of a dead value are stale.
            if (_ssa.IsDead(value))
                continue;
            if (!_ssa.Uses(value).Any(use => !_seen.Contains(use)) && !_ssa.IsSelectedAcrossBlocks(value))
                continue;

            if (HasNoStructValue(value)) continue;

            outputs[value] = Resolve(value);
        }

        foreach (var phi in _ssa.Phis)
        {
            if (_ssa.IsDead(phi.Result))
                continue;
            foreach (var (pred, incoming) in phi.Sources)
                if (ReferenceEquals(pred, _block) || ReferenceEquals(incoming.DefBlock, _block))
                {
                    if (HasNoStructValue(incoming)) continue;

                    outputs[incoming] = Resolve(incoming);
                }
        }

        if (_referenceKinds is { } known)
            foreach (var (value, id) in outputs)
                known.Record(value, _core.ReferenceKinds.Of(id));

        if (_concreteTypes is { } types)
            foreach (var (value, id) in outputs)
                if (_concreteType.TryGetValue(id, out var typeId))
                    types[value] = typeId;

        return outputs;
    }
}
