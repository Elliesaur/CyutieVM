using CyutieVM.Core.EGraph;
using CyutieVM.Core.Values;

namespace CyutieVM.Core.Select.Lowering;

internal sealed partial class LiftCore
{
    internal EClassId EmitBox(int targetTypeId, EClassId value)
    {
        var baseAddr = Alloc(Geometry.BoxedSize);

        var key = Geometry.TagFor(targetTypeId);
        var keyConst = EmitConst(Value.I64(key));
        EmitStoreInd(baseAddr, keyConst, Geometry.TagOffset);
        EmitStoreInd(baseAddr, value, Geometry.BoxedValuePlace);

        return baseAddr;
    }

    internal EClassId EmitUnbox(int targetTypeId, EClassId boxed)
    {
        var source = CastGuard(NullChecked(boxed), targetTypeId, Geometry.TagOffset);
        return EmitLoadInd(source, Geometry.BoxedValuePlace);
    }

    internal EClassId EmitBox(int targetTypeId, IReadOnlyList<EClassId> fieldValues)
    {
        var baseAddr = Alloc(Geometry.BoxedValuePlace + fieldValues.Count);

        var key = Geometry.TagFor(targetTypeId);
        var keyConst = EmitConst(Value.I64(key));
        EmitStoreInd(baseAddr, keyConst, Geometry.TagOffset);

        for (var i = 0; i < fieldValues.Count; i++)
            EmitStoreInd(baseAddr, fieldValues[i], Geometry.BoxedValuePlace + i);

        return baseAddr;
    }

    internal IReadOnlyList<EClassId> EmitUnbox(int targetTypeId, EClassId boxed, int fieldCount)
    {
        var source = CastGuard(NullChecked(boxed), targetTypeId, Geometry.TagOffset);
        var fields = new EClassId[fieldCount];
        for (var i = 0; i < fieldCount; i++)
            fields[i] = EmitLoadInd(source, Geometry.BoxedValuePlace + i);
        return fields;
    }

    internal EClassId EmitMkRefAny(int targetTypeId, EClassId pointer)
    {
        var baseAddr = Alloc(Geometry.TypedRefSize);

        EmitStoreInd(baseAddr, pointer, Geometry.TypedRefPointerPlace);
        var token = Geometry.TagFor(targetTypeId);
        var tokenConst = EmitConst(Value.I64(token));
        EmitStoreInd(baseAddr, tokenConst, Geometry.TypedRefTokenPlace);

        return baseAddr;
    }

    internal EClassId EmitRefAnyVal(int targetTypeId, EClassId typedRef)
    {
        var source = CastGuard(NullChecked(typedRef), targetTypeId, Geometry.TypedRefTokenPlace);
        return EmitLoadInd(source, Geometry.TypedRefPointerPlace);
    }

    /// <summary>Lowers <c>refanytype</c> as a load of the stored token with no check.</summary>
    internal EClassId EmitRefAnyType(EClassId typedRef)
    {
        return EmitLoadInd(typedRef, Geometry.TypedRefTokenPlace);
    }
}
