using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using CyutieVM.Core.Compile.Layout;
using CyutieVM.Core.EGraph;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Front.Reflection;
using CyutieVM.Core.Values;
using CyutieVM.Core.Vm;
using CyutieVM.Core.Vm.Heap;

namespace CyutieVM.Core.Select.Lowering;

// An array is a length header and a flat run of cells.
internal sealed partial class LiftCore
{
    private const int OneByteElementsPerCell = 8;

    // The cell of an element is its index shifted right by this. Its bit offset is the remainder shifted left by this.
    private const int OneByteIndexShift = 3;

    private const int OneByteBits = 8;

    private const long OneByteMask = 0xFF;

    /// <summary>Gets or sets the module used to reference a host member that this lowering adds itself.</summary>
    internal ModuleDefinition? Module { get; set; }

    internal ElementLayout Elements { get; set; } = ElementLayout.CellEach;

    /// <summary>Determines whether the host made an array.</summary>
    internal bool IsHostArray(EClassId array)
    {
        return Module is not null && ReferenceKinds.Of(array) == ReferenceKind.Handle && !IsNull(array);
    }

    /// <summary>
    ///     Determines whether a value is the null constant. It is recorded as the host's because the object table
    ///     resolves it.
    /// </summary>
    internal bool IsNull(EClassId value)
    {
        var none = Value.Ref(Boundary.NullHandle);
        foreach (var node in Graph.Classes()[Graph.Find(value)])
            if (node.Op == ENodeOp.Const && node.Constant.Equals(none))
                return true;

        return false;
    }

    internal EClassId EmitHostArrayLength(EClassId array)
    {
        var module = HostModule();
        var corlib = module.CorLibTypeFactory;
        var arrays = new TypeReference(module, corlib.CorLibScope, "System", "Array");

        return EmitExternalCall(
            ExternalBinder.Resolve(
                new MemberReference(arrays, "get_Length", MethodSignature.CreateInstance(corlib.Int32))),
            [array]);
    }

    internal EClassId EmitHostArrayElement(EClassId array, EClassId index, TypeSignature element)
    {
        var held = new GenericParameterSignature(GenericParameterType.Type, 0);
        var item = ListMember(
            element, "get_Item", MethodSignature.CreateInstance(held, [HostModule().CorLibTypeFactory.Int32]));

        return EmitExternalCall(ExternalBinder.Resolve(item), [array, index]);
    }

    internal void EmitHostArrayStore(EClassId array, EClassId index, EClassId value, TypeSignature element)
    {
        var corlib = HostModule().CorLibTypeFactory;
        var held = new GenericParameterSignature(GenericParameterType.Type, 0);
        var item = ListMember(
            element, "set_Item", MethodSignature.CreateInstance(corlib.Void, [corlib.Int32, held]));

        EmitExternalCall(ExternalBinder.Resolve(item), [array, index, value]);
    }

    private MemberReference ListMember(TypeSignature element, string name, MethodSignature signature)
    {
        var module = HostModule();
        var lists = new TypeReference(
            module, module.CorLibTypeFactory.CorLibScope, "System.Collections.Generic", "IList`1");

        return new MemberReference(
            new TypeSpecification(new GenericInstanceTypeSignature(lists, false, [element])), name, signature);
    }

    private ModuleDefinition HostModule()
    {
        return Module
               ?? throw new UnsupportedIlException(null,
                   "An array the host made is read here and this lowering holds no module to name the host's own "
                   + "reading of it from.");
    }

    /// <summary>Determines whether arrays of an element type are kept eight to a cell.</summary>
    internal bool IsPacked(ITypeDescriptor? element)
    {
        return Elements.Packs(element);
    }

    // Element i of a packed array is byte i mod 8 of cell i div 8.
    private (EClassId Cell, EClassId Shift) PackedPlace(EClassId array, EClassId index)
    {
        var shift = EmitConst(Value.I64(OneByteIndexShift));
        var cell = ElementAddress(array, Graph.Add(new ENode(ENodeOp.Shr, [index, shift])));
        var within = Graph.Add(new ENode(ENodeOp.And, [index, EmitConst(Value.I64(OneByteElementsPerCell - 1))]));

        return (cell, Graph.Add(new ENode(ENodeOp.Shl, [within, shift])));
    }

    private EClassId LoadPacked(EClassId array, EClassId index, bool signed)
    {
        var (cell, shift) = PackedPlace(array, index);
        var moved = Graph.Add(new ENode(ENodeOp.Shr, [EmitLoadInd(cell, 0), shift]));

        return EmitTruncate(
            Graph.Add(new ENode(ENodeOp.And, [moved, EmitConst(Value.I64(OneByteMask))])), OneByteBits, signed);
    }

    // The whole cell is read and written back. The analysis that chooses packing proves that no second thread writes a
    // neighbour in between.
    private void StorePacked(EClassId array, EClassId index, EClassId value)
    {
        var (cell, shift) = PackedPlace(array, index);
        var mask = Graph.Add(new ENode(ENodeOp.Shl, [EmitConst(Value.I64(OneByteMask)), shift]));
        var kept = Graph.Add(new ENode(ENodeOp.And,
            [EmitLoadInd(cell, 0), Graph.Add(new ENode(ENodeOp.Not, [mask]))]));
        var placed = Graph.Add(new ENode(ENodeOp.Shl,
            [Graph.Add(new ENode(ENodeOp.And, [value, EmitConst(Value.I64(OneByteMask))])), shift]));

        EmitStoreInd(cell, Graph.Add(new ENode(ENodeOp.Or, [kept, placed])), 0);
    }

    internal static IReadOnlyList<long> PackedCells(IReadOnlyList<long> elements)
    {
        var cells = new long[(elements.Count + OneByteElementsPerCell - 1) / OneByteElementsPerCell];
        for (var at = 0; at < elements.Count; at++)
            cells[at / OneByteElementsPerCell] |=
                (elements[at] & OneByteMask) << (at % OneByteElementsPerCell * OneByteBits);

        return cells;
    }

    private EClassId ElementCells(EClassId length, int cellsPerElement, bool packed)
    {
        if (!packed) return ScaleByCells(length, cellsPerElement);

        var rounded = Graph.Add(new ENode(ENodeOp.Add, [length, EmitConst(Value.I64(OneByteElementsPerCell - 1))]));

        return Graph.Add(new ENode(ENodeOp.Shr, [rounded, EmitConst(Value.I64(OneByteIndexShift))]));
    }

    internal static long ArrayLayoutOf(ITypeDefOrRef? element, int cellsPerElement)
    {
        if (!ReferenceCells.MayRefer(element)) return CollectedHeap.NoReferences;

        return cellsPerElement == 1 && ReferenceCells.IsReference(element)
            ? CollectedHeap.ReferenceElements
            : CollectedHeap.AllPositions;
    }

    private EClassId GuardArrayLength(EClassId length)
    {
        // A negative allocation length raises an overflow in the CLR and a catch clause names that type.
        return BoundsCheck(length, EmitConst(Value.I64(long.MaxValue)), SynthesizedFault.Overflow);
    }

    internal EClassId EmitNewArr(
        EClassId length, int cellsPerElement = 1, long layout = CollectedHeap.AllPositions, bool packed = false)
    {
        length = GuardArrayLength(length);
        if (AllocationHostCall is { } hostCall)
        {
            var size = Graph.Add(new ENode(ENodeOp.Add,
                [ElementCells(length, cellsPerElement, packed), EmitConst(Value.I64(Geometry.ArrayElementBase))]));
            var requested = layout == CollectedHeap.NoReferences
                ? size
                : Graph.Add(new ENode(ENodeOp.Add, [size, EmitConst(Value.I64(PackSizeAndLayout(0, layout)))]));
            var taken = Taken(size, hostCall, requested);
            EmitStoreInd(taken, length, Geometry.ArrayLengthPlace);

            return taken;
        }

        // The cursor is a per-thread cell and two threads that allocate at once each bump their own.
        var bumpCell = EmitConst(Value.I64(Geometry.HeapCursorCell));

        var oldTop = Graph.Add(new ENode(ENodeOp.Load, [bumpCell, Effect], aux: 0));
        Effect = oldTop;

        // The header records the element count that bounds checks and ldlen read.
        var headerCell = EmitConst(Value.I64(Geometry.ArrayElementBase));
        var blockSize = Graph.Add(new ENode(ENodeOp.Add,
            [ElementCells(length, cellsPerElement, packed), headerCell]));
        var newTop = Graph.Add(new ENode(ENodeOp.Add, [oldTop, blockSize]));

        if (!StaticHeapIsBounded) RaiseIfPastHeap(newTop);

        var bumpStore = Graph.Add(new ENode(ENodeOp.Store, [bumpCell, newTop, Effect], aux: 0));
        Effect = bumpStore;

        EmitStoreInd(oldTop, length, Geometry.ArrayLengthPlace);
        return oldTop;
    }

    internal EClassId EmitLdLen(EClassId array)
    {
        return IsHostArray(array)
            ? EmitHostArrayLength(array)
            : EmitLoadInd(NullChecked(array), Geometry.ArrayLengthPlace);
    }

    internal EClassId EmitSecretUnlock(EClassId candidate)
    {
        var length = EmitLdLen(candidate);
        var characters = EmitBinary(ENodeOp.Add, candidate,
            EmitConst(Value.I64(Geometry.ArrayElementBase)));

        var hostCall = Graph.Add(new ENode(ENodeOp.Syscall, [characters, length, Effect],
            aux: Boundary.BindSecret));
        Effect = hostCall;

        return hostCall;
    }

    internal EClassId EmitSecretUnlockText(EClassId candidate)
    {
        var hostCall = Graph.Add(new ENode(ENodeOp.Syscall, [candidate, Effect],
            aux: Boundary.BindSecretText));
        Effect = hostCall;

        return hostCall;
    }

    private EClassId ElementAddress(EClassId array, EClassId index, int cellsPerElement = 1)
    {
        var scaled = ScaleByCells(index, cellsPerElement);
        var elementBase = EmitConst(Value.I64(Geometry.ArrayElementBase));
        var offsetFromArray = Graph.Add(new ENode(ENodeOp.Add, [scaled, elementBase]));
        return Graph.Add(new ENode(ENodeOp.Add, [array, offsetFromArray]));
    }

    private EClassId ScaleByCells(EClassId count, int cellsPerElement)
    {
        if (cellsPerElement <= 1) return count;

        EClassId? total = null;
        for (var bit = 0; 1 << bit <= cellsPerElement; bit++)
        {
            if ((cellsPerElement & (1 << bit)) == 0) continue;

            var term = bit == 0
                ? count
                : Graph.Add(new ENode(ENodeOp.Shl, [count, EmitConst(Value.I64(bit))]));

            total = total is { } running
                ? Graph.Add(new ENode(ENodeOp.Add, [running, term]))
                : term;
        }

        return total ?? count;
    }
}
