using AsmResolver.DotNet;
using AsmResolver.DotNet.Collections;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Compile.Layout;
using CyutieVM.Core.EGraph;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Front.Structs;
using CyutieVM.Core.Values;
using Echo.Ast;
using Echo.Code;

namespace CyutieVM.Core.Select.Lowering;

internal sealed partial class BlockLowerer
{
    private sealed class Scope : IStatementScope
    {
        private readonly BlockLowerer _lowerer;

        internal Scope(BlockLowerer lowerer)
        {
            _lowerer = lowerer;
        }

        public LiftCore Core => _lowerer._core;

        public StructShapeResolver Shapes => _lowerer._structShapes;

        public IReadOnlyDictionary<TypeDefinition, TypeShape> ObjectShapes => _lowerer._objectShapes;

        public Dictionary<(object Receiver, string Field), EClassId> StructFields => _lowerer._structFields;

        public Dictionary<IVariable, FieldAlias> FieldAliases => _lowerer._fieldAddressAliases;

        public (EClassId Id, Width Width) Eval(Expression<CilInstruction> expression)
        {
            return _lowerer.Eval(expression);
        }

        public EClassId? RegionOf(object receiver)
        {
            return _lowerer.MemoryBackedPointer(receiver);
        }

        public EClassId UndefinedField(object receiver, string path, CilInstruction instruction, string use)
        {
            throw _lowerer.Unsupported(instruction,
                $"Struct field {path} has no definition in this block. A cross-block scalarized struct {use} "
                + "is not yet supported.");
        }

        public EClassId InitialParamField(Parameter parameter, StructShape shape, string path)
        {
            return _lowerer.InitialParamFieldValue(parameter, shape, path);
        }

        public void Note(EClassId value, CilInstruction instruction)
        {
        }

        public void MarkSeen(Expression<CilInstruction> receiver)
        {
            _lowerer.MarkReceiverSeen(receiver);
        }

        public Exception Unsupported(CilInstruction? instruction, string reason)
        {
            return _lowerer.Unsupported(instruction, reason);
        }
    }
}
