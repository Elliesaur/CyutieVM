using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Compile.ExceptionHandling;
using CyutieVM.Core.EGraph;
using CyutieVM.Core.Front.Analysis;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Front.Arrays;
using CyutieVM.Core.Front.Cil.Patterns;
using CyutieVM.Core.Front.Metadata;
using CyutieVM.Core.Select.Lowering.Rules;
using CyutieVM.Core.Values;

namespace CyutieVM.Core.Select.Lowering;

internal sealed partial class BlockLowerer
{
    private readonly MetadataBoundLowering _metadata;
    private sealed class Context : ILoweringContext
    {
        private readonly BlockLowerer _lowerer;

        internal Context(BlockLowerer lowerer)
        {
            _lowerer = lowerer;
        }

        public LiftCore Core => _lowerer._core;

        public EClassId ReadValue(CilInstruction instruction)
        {
            return _lowerer.ReadUse(instruction).Id;
        }

        public (EClassId Id, Width Width)? BindValue(CilInstruction instruction, EClassId value)
        {
            return _lowerer.BindDef(instruction, value);
        }

        public Width WidthOf(CilInstruction instruction)
        {
            return UseWidth(instruction);
        }

        public bool IsDeadStore(CilInstruction instruction)
        {
            return _lowerer._ssa.IsDeadStore(instruction);
        }

        public int FieldOffsetOf(CilInstruction instruction)
        {
            return _lowerer.FieldOffset(instruction);
        }

        public int StaticOffsetOf(CilInstruction instruction)
        {
            return _lowerer.StaticOffset(instruction);
        }

        public bool HasObjectReceiver(CilInstruction instruction)
        {
            return MetadataFacts.HasObjectReceiver(instruction);
        }

        public bool IsOneCellArrayElement(CilInstruction instruction)
        {
            return instruction.Operand is ITypeDefOrRef elementType
                   && _lowerer.IsOneCellArrayElement(elementType);
        }

        public bool IsEngineArray(EClassId value)
        {
            return _lowerer.IsEngineArray(value);
        }

        public Reached? ReachOf(CilInstruction consumer, int depth)
        {
            return _lowerer.ReachOf(consumer, depth);
        }

        public bool IsKeyedTest(CilInstruction instruction)
        {
            // Reading what reaches a test analyzes the whole program.
            if (!_lowerer._core.Geometry.HasQuestions
                || ReachOf(instruction, 0) is not { } reached
                || (reached.Kinds & ObjectKinds.Delegate) != 0)
                return false;

            var shapes = _lowerer._objectShapes;

            return !reached.Classes.Any
                   && reached.Classes.Made.All(
                       made => shapes.TryGetValue(made, out var shape) && shape.Layout.IsPolymorphic);
        }

        public SzArrayTypeSignature? HostedLiteralOf(CilInstruction store)
        {
            return _lowerer._method?.CilMethodBody is { } body
                ? HostedLiterals.Stored(store, LiftedBody.Of(body).Stack)
                : null;
        }

        public int ArrayElementCells(CilInstruction instruction)
        {
            return instruction.Operand is ITypeDefOrRef elementType
                ? _lowerer.ArrayElementCells(elementType)
                : 0;
        }

        public bool TryTypeIdOf(CilInstruction instruction, out int typeId, out string? refusal)
        {
            return MetadataFacts.TryShapedTypeId(
                instruction, _lowerer._objectShapes, _lowerer._specializedTypes, out typeId, out refusal);
        }

        public bool TryTypeIdsOf(
            CilInstruction instruction, out IReadOnlyList<int> typeIds, out string? refusal)
        {
            return MetadataFacts.TryShapedTypeIds(
                instruction, _lowerer._objectShapes, _lowerer._specializedTypes, out typeIds, out refusal);
        }

        public bool TryFrameworkTypeIndexOf(CilInstruction instruction, out int typeIndex, out string? refusal)
        {
            return MetadataFacts.TryFrameworkTypeIndex(instruction, _lowerer._core.Externals, out typeIndex,
                out refusal);
        }

        public bool TryHostTypeIndexOf(CilInstruction instruction, out int typeIndex)
        {
            typeIndex = 0;
            if (instruction.Operand is not ITypeDefOrRef target || OwnDefinitions.FindType(target) is not null)
                return false;

            return MetadataFacts.TryHostTypeIndex(target, _lowerer._core.Externals, out typeIndex, out _);
        }

        public bool TryUnderlyingIndexOf(TypeDefinition enumeration, out int typeIndex)
        {
            typeIndex = 0;

            return enumeration.GetEnumUnderlyingType()?.ToTypeDefOrRef() is { } underlying
                   && MetadataFacts.TryHostTypeIndex(underlying, _lowerer._core.Externals, out typeIndex, out _);
        }

        public bool TryMixedTypeTestOf(
            CilInstruction instruction, out int typeIndex, out IReadOnlyList<int> typeIds, out string? refusal)
        {
            return MetadataFacts.TryMixedTypeTest(instruction, _lowerer._core.Externals, _lowerer._objectShapes,
                out typeIndex, out typeIds, out refusal);
        }

        public bool TryHostTypeTestOf(
            CilInstruction instruction, out int typeIndex, out IReadOnlyList<int> typeIds)
        {
            return MetadataFacts.TryHostTypeTest(instruction, _lowerer._core.Externals, _lowerer._objectShapes,
                out typeIndex, out typeIds);
        }

        public bool IsEngineDelegateTest(CilInstruction instruction)
        {
            return _lowerer._conventions is { DelegatesAsObjects.Count: > 0 } plan
                   && instruction.Operand is ITypeDefOrRef { FullName: { } name } type
                   && (plan.ConstructedDelegates.Contains(name) || FrameworkTypes.IsDelegateBase(type));
        }

        public EClassId LowerHostValue(CilInstruction instruction, EClassId operand)
        {
            return instruction.OpCode.Code == CilCode.Box
                ? _lowerer.BoxHostValue(instruction, operand)
                : _lowerer.UnboxHostValue(instruction, operand);
        }

        public bool LoadsOnlyHostObjects(CilInstruction instruction)
        {
            return MetadataFacts.LoadsOnlyHostObjects(instruction);
        }

        public TypeSignature? ArrayElementTypeOf(CilInstruction instruction)
        {
            if (_lowerer._method?.CilMethodBody is not { } body) return null;

            // The array is below the index an element read takes.
            return LiftedBody.Of(body).Stack.Find(instruction, 1) is { } array
                   && StackProducers.TypeOf(array, body) is SzArrayTypeSignature { BaseType: var element }
                ? element
                : null;
        }

        public void NoteConcreteTypeOfLoad(CilInstruction instruction, EClassId loaded)
        {
            if (_lowerer._concreteFieldOf is { } fieldOf
                && instruction.Operand is FieldDefinition field
                && fieldOf(field) is { } typeId)
                _lowerer._concreteType[loaded] = typeId;
        }

        public bool TryFoldStatic(CilInstruction instruction, out Value constant)
        {
            return _lowerer.IsFolded(instruction, out constant);
        }

        public bool IsInFlightException(EClassId value)
        {
            return _lowerer._exceptionObjects.Contains(value);
        }

        public bool TryExceptionMaskOf(CilInstruction instruction, out long mask)
        {
            mask = ExceptionMask.None;
            return (instruction.Operand as ITypeDefOrRef)?.FullName is { } name
                   && _lowerer._exceptionTypes is { } table
                   && table.TryCatchMask(name, out mask);
        }

        public Exception Unsupported(CilInstruction? instruction, string reason)
        {
            return _lowerer.Unsupported(instruction, reason);
        }
    }
}
