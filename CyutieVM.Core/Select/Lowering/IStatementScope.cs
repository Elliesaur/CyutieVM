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

internal interface IStatementScope
{
    LiftCore Core { get; }

    StructShapeResolver Shapes { get; }

    IReadOnlyDictionary<TypeDefinition, TypeShape> ObjectShapes { get; }

    Dictionary<(object Receiver, string Field), EClassId> StructFields { get; }

    Dictionary<IVariable, FieldAlias> FieldAliases { get; }

    (EClassId Id, Width Width) Eval(Expression<CilInstruction> expression);

    /// <summary>Gets the pointer to a receiver's region. It is <c>null</c> when the receiver is scalarized.</summary>
    EClassId? RegionOf(object receiver);

    /// <summary>Returns a zero or a refusal for a scalarized field that has no value yet.</summary>
    EClassId UndefinedField(object receiver, string path, CilInstruction instruction, string use);

    EClassId InitialParamField(Parameter parameter, StructShape shape, string path);

    void Note(EClassId value, CilInstruction instruction);

    /// <summary>Marks a receiver expression as consumed without being evaluated.</summary>
    void MarkSeen(Expression<CilInstruction> receiver);

    Exception Unsupported(CilInstruction? instruction, string reason);
}
