using AsmResolver.DotNet;
using CyutieVM.Core.Compile.Layout;
using CyutieVM.Core.Front.Ssa;
using CyutieVM.Core.Passes.Analyses;

namespace CyutieVM.Core.Select.Lowering;

// A block input is opaque except for whether the producing block found a reference to be a host object or a dissolved
// one.
internal sealed partial class BlockLowerer
{
    private readonly ReferenceKindMap<SsaValue>? _referenceKinds;

    private SsaFacts<AgreementFact<int>>? _phiTypes;

    private SsaFacts<AgreementFact<ReferenceKind>>? _phiKinds;

    private int? ConcreteTypeOf(SsaValue value)
    {
        if (IsReceiver(value) && ExactReceiverShape() is { } receiver) return receiver.TypeId;
        if (_concreteTypes is null) return LocalTypeOf(value);
        if (!value.IsPhi) return ProvenTypeOf(value) ?? LocalTypeOf(value);

        _phiTypes ??= AgreementFlow<int>.Resolve(_ssa,
            source => ProvenTypeOf(source) is { } typeId
                ? AgreementFact<int>.Known(typeId)
                : IsNull(source)
                    ? AgreementFact<int>.Unreached
                    : AgreementFact<int>.Conflict);

        var fact = _phiTypes.Of(value);

        return fact.State switch
        {
            AgreementState.Known => fact.Value,
            AgreementState.Conflict => null,
            _ => LocalTypeOf(value)
        };
    }

    private int? ProvenTypeOf(SsaValue value)
    {
        int? recorded = _concreteTypes is { } types && types.TryGetValue(value, out var typeId) ? typeId : null;
        int? proven = _provenValues?.Of(value).Type is { State: AgreementState.Known } fact ? fact.Value : null;

        if (recorded is { } lowered && proven is { } before && lowered != before)
            throw new InvalidOperationException(
                $"{value} in '{_method?.FullName ?? "an unnamed method"}' is lowered as concrete type {lowered} "
                + $"and proven before lowering to be concrete type {before}.");

        return recorded ?? proven;
    }

    private bool IsNull(SsaValue value)
    {
        return _provenValues?.Of(value) is { OnlyNull: true, Type.State: AgreementState.Conflict };
    }

    private bool MayBeNull(SsaValue value)
    {
        return _provenValues?.Of(value).MayBeNull ?? false;
    }

    private int? LocalTypeOf(SsaValue value)
    {
        return _localTypes is { } locals
               && value.Variable is { IsParameter: false } variable
               && locals.TryGetValue(variable.Index, out var typeId)
            ? typeId
            : null;
    }

    private TypeShape? ReceiverShape()
    {
        return _method is { IsStatic: false, DeclaringType: { } declaring }
               && _objectShapes.TryGetValue(declaring, out var shape)
            ? shape
            : null;
    }

    // The receiver has exactly the declaring type only where no laid out type derives from it. An interface's own body
    // runs on any implementing class.
    private TypeShape? ExactReceiverShape()
    {
        if (ReceiverShape() is not { } shape) return null;

        var declaring = _method!.DeclaringType;
        if (declaring is { IsInterface: true }) return null;
        return _objectShapes.Keys.Any(type => Inherits(type, declaring)) ? null : shape;
    }

    private static bool Inherits(TypeDefinition type, TypeDefinition? ancestor)
    {
        for (var above = type.BaseType as TypeDefinition; above is not null; above = above.BaseType as TypeDefinition)
            if (ReferenceEquals(above, ancestor))
                return true;

        return false;
    }

    private static bool IsReceiver(SsaValue value)
    {
        return value.Variable is { IsParameter: true, Index: < 0 };
    }

    private ReferenceKind ReferenceKindOf(SsaValue value)
    {
        if (ReceiverShape() is not null && IsReceiver(value)) return ReferenceKind.Pointer;
        if (_referenceKinds is null) return ReferenceKind.Unknown;
        if (!value.IsPhi) return ProvenKindOf(value);

        _phiKinds ??= AgreementFlow<ReferenceKind>.Resolve(_ssa,
            source => ProvenKindOf(source) is var kind && kind != ReferenceKind.Unknown
                ? AgreementFact<ReferenceKind>.Known(kind)
                : AgreementFact<ReferenceKind>.Conflict);

        var fact = _phiKinds.Of(value);

        return fact.State == AgreementState.Known ? fact.Value : ReferenceKind.Unknown;
    }

    private ReferenceKind ProvenKindOf(SsaValue value)
    {
        var recorded = _referenceKinds?.Of(value) ?? ReferenceKind.Unknown;
        var proven = _provenValues?.Of(value).Kind is { State: AgreementState.Known } fact
            ? fact.Value
            : ReferenceKind.Unknown;

        if (recorded != ReferenceKind.Unknown && proven != ReferenceKind.Unknown && recorded != proven)
            throw new InvalidOperationException(
                $"{value} in '{_method?.FullName ?? "an unnamed method"}' is lowered as a {recorded} "
                + $"and proven before lowering to be a {proven}.");

        return recorded != ReferenceKind.Unknown ? recorded : proven;
    }
}
