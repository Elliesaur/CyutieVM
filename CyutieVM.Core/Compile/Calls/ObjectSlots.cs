using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Collections;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Front.Metadata;
using CyutieVM.Core.Front.Structs;
using Echo.DataFlow;

namespace CyutieVM.Core.Compile.Calls;

/// <summary>
///     Finds where a body moves a value into a place declared as an object and the instructions that made the value.
/// </summary>
internal sealed class ObjectSlots
{
    private const string ObjectName = "System.Object";

    private readonly CilMethodBody _body;
    private readonly bool _exact;
    private readonly Action<DataFlowNode<CilInstruction>, int, IReadOnlyList<ProducerInfo>> _onReached;
    private readonly Action<TypeSignature>? _onBoxed;

    public ObjectSlots(
        CilMethodBody body,
        bool exact,
        Action<DataFlowNode<CilInstruction>, int, IReadOnlyList<ProducerInfo>> reached,
        Action<TypeSignature>? boxed = null)
    {
        _body = body;
        _exact = exact;
        _onReached = reached;
        _onBoxed = boxed;
    }

    /// <summary>Gets the data flow graph of the body after <see cref="Run" /> has built it.</summary>
    public DataFlowGraph<CilInstruction>? Graph { get; private set; }

    /// <summary>Reads every place of the body. Returns false when no data flow graph could be built.</summary>
    public bool Run()
    {
        DataFlowGraph<CilInstruction> graph;
        try
        {
            _body.Instructions.CalculateOffsets();
            graph = StackArchitecture.BuildGraph(_body);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return false;
        }

        Graph = graph;
        foreach (var node in graph.Nodes)
            if (!node.IsExternal && node.Instruction is { } instruction)
                Read(node, instruction);

        return true;
    }

    private void Read(DataFlowNode<CilInstruction> node, CilInstruction instruction)
    {
        switch (instruction.OpCode.Code)
        {
            case CilCode.Call or CilCode.Callvirt or CilCode.Newobj:
                ReadCall(node, instruction);
                break;
            case CilCode.Stfld or CilCode.Stsfld:
                if (instruction.Operand is IFieldDescriptor { Signature: { } field })
                    Note(node, 0, field.FieldType);
                break;
            case CilCode.Stelem_Ref:
                if (IsObjectAt(node, 2, static type => type is SzArrayTypeSignature array ? array.BaseType : null))
                    Reached(node, 0);
                break;
            case CilCode.Stelem:
                if (instruction.Operand is ITypeDefOrRef target) Note(node, 0, SignatureOf(target));
                break;
            case CilCode.Stind_Ref:
                if (IsObjectAt(node, 1, static type => type is ByReferenceTypeSignature pointer ? pointer.BaseType : null))
                    Reached(node, 0);
                break;
            case CilCode.Stobj:
                if (instruction.Operand is ITypeDefOrRef stored) Note(node, 0, SignatureOf(stored));
                break;
            case CilCode.Ret:
                if (_body.Owner?.Signature is { ReturnType.ElementType: not ElementType.Void } signature)
                    Note(node, 0, signature.ReturnType);
                break;
            case CilCode.Box:
                if (_onBoxed is not null && instruction.Operand is ITypeDefOrRef boxed)
                {
                    _onBoxed(SignatureOf(boxed));
                    Reached(node, 0);
                }

                break;
            default:
                if (instruction.IsStloc())
                    Note(node, 0, instruction.GetLocalVariable(_body.LocalVariables).VariableType);
                else if (instruction.IsStarg() && instruction.Operand is Parameter parameter)
                    Note(node, 0, parameter.ParameterType);

                break;
        }
    }

    private void ReadCall(DataFlowNode<CilInstruction> node, CilInstruction instruction)
    {
        if (instruction.Operand is not IMethodDescriptor { Signature: { } signature } called) return;
        if (instruction.OpCode.Code == CilCode.Newobj && DelegateShape.IsDelegateConstructor(called)) return;

        var owner = called.DeclaringType?.FullName;
        var name = called.Name?.ToString();
        if (owner is "System.Threading.Interlocked" or "System.Threading.Volatile") return;
        if (FrameworkTypes.IsDelegateBase(called.DeclaringType) && IsLowered(name)) return;

        var generics = AsmResolver.DotNet.Signatures.GenericContext.FromMethod(called);
        var count = signature.ParameterTypes.Count;
        for (var i = 0; i < count; i++)
            Note(node, count - 1 - i, signature.ParameterTypes[i].InstantiateGenericTypes(generics));

        var skipsReceiver = owner == ObjectName && name is "GetHashCode" or "Equals";
        if (signature.HasThis && instruction.OpCode.Code != CilCode.Newobj && !skipsReceiver && IsSlot(owner))
            Reached(node, count);
    }

    private bool IsSlot(string? name)
    {
        return _exact ? name == ObjectName : DelegatesAsObjects.IsObjectLike(name);
    }

    private void Note(DataFlowNode<CilInstruction> node, int depth, TypeSignature? declared)
    {
        if (IsSlot(declared?.FullName)) Reached(node, depth);
    }

    private void Reached(DataFlowNode<CilInstruction> node, int depth)
    {
        _onReached(node, depth, Producers(node, depth, []));
    }

    private bool IsObjectAt(DataFlowNode<CilInstruction> node, int depth, Func<TypeSignature?, TypeSignature?> held)
    {
        var producers = Producers(node, depth, []);
        if (_exact)
            return producers.Count > 0 && producers.All(one => held(one.Type)?.IsTypeOf("System", "Object") == true);

        foreach (var one in producers)
            if (held(one.Type) is not { } inner || DelegatesAsObjects.IsObjectLike(inner.FullName))
                return true;

        return false;
    }

    private List<ProducerInfo> Producers(DataFlowNode<CilInstruction> node, int depth, HashSet<DataFlowNode<CilInstruction>> path)
    {
        var found = new List<ProducerInfo>();
        Gather(node, depth, found, path);

        return found;
    }

    private void Gather(
        DataFlowNode<CilInstruction> node, int depth, List<ProducerInfo> found, HashSet<DataFlowNode<CilInstruction>> path)
    {
        var index = node.StackDependencies.Count - 1 - depth;
        if (index < 0) return;

        foreach (var source in node.StackDependencies[index])
            GatherFrom(source.Node, found, path);
    }

    private void GatherFrom(DataFlowNode<CilInstruction> producer, List<ProducerInfo> found, HashSet<DataFlowNode<CilInstruction>> path)
    {
        if (producer.IsExternal || producer.Instruction is not { } instruction || !path.Add(producer)) return;

        void Add(TypeSignature? type)
        {
            found.Add(new ProducerInfo(producer, type));
        }

        try
        {
            switch (instruction.OpCode.Code)
            {
                case CilCode.Dup:
                    Gather(producer, 0, found, path);
                    break;
                case CilCode.Ldind_Ref:
                    foreach (var pointer in Producers(producer, 0, path))
                        Add((pointer.Type as ByReferenceTypeSignature)?.BaseType);
                    break;
                case CilCode.Ldelem_Ref:
                    foreach (var array in Producers(producer, 1, path))
                        Add((array.Type as SzArrayTypeSignature)?.BaseType);
                    break;
                case CilCode.Ldobj or CilCode.Ldelem or CilCode.Castclass or CilCode.Isinst or CilCode.Unbox_Any
                    when instruction.Operand is ITypeDefOrRef target:
                    Add(SignatureOf(target));
                    break;
                case CilCode.Ldloca or CilCode.Ldloca_S when instruction.Operand is CilLocalVariable local:
                    Add(new ByReferenceTypeSignature(local.VariableType));
                    break;
                case CilCode.Ldarga or CilCode.Ldarga_S when instruction.Operand is Parameter argument:
                    Add(new ByReferenceTypeSignature(argument.ParameterType));
                    break;
                case CilCode.Ldflda or CilCode.Ldsflda when instruction.Operand is IFieldDescriptor { Signature: { } address }:
                    Add(new ByReferenceTypeSignature(address.FieldType));
                    break;
                case CilCode.Ldelema when instruction.Operand is ITypeDefOrRef element:
                    Add(new ByReferenceTypeSignature(SignatureOf(element)));
                    break;
                case CilCode.Newarr when instruction.Operand is ITypeDefOrRef item:
                    Add(new SzArrayTypeSignature(SignatureOf(item)));
                    break;
                case CilCode.Ldfld or CilCode.Ldsfld when instruction.Operand is IFieldDescriptor { Signature: { } loaded }:
                    Add(loaded.FieldType);
                    break;
                case CilCode.Newobj when instruction.Operand is IMethodDescriptor { DeclaringType: ITypeDefOrRef made }:
                    Add(SignatureOf(made));
                    break;
                case CilCode.Call or CilCode.Callvirt when instruction.Operand is IMethodDescriptor { Signature: { } called } method:
                    Add(called.ReturnType.InstantiateGenericTypes(AsmResolver.DotNet.Signatures.GenericContext.FromMethod(method)));
                    break;
                default:
                    if (instruction.IsLdloc())
                        Add(instruction.GetLocalVariable(_body.LocalVariables).VariableType);
                    else if (instruction.IsLdarg() && _body.Owner is { } owner)
                        Add(instruction.GetParameter(owner.Parameters).ParameterType);
                    else if (_exact && instruction.OpCode.Code != CilCode.Ldnull)
                        Add(null);
                    break;
            }
        }
        finally
        {
            path.Remove(producer);
        }
    }

    private static TypeSignature SignatureOf(ITypeDefOrRef type)
    {
        if (type is TypeSpecification { Signature: { } signature }) return signature;

        return type.ToTypeSignature(type is TypeDefinition { IsValueType: true });
    }

    private static bool IsLowered(string? name)
    {
        return name is "get_Target" or "Combine" or "Remove" or "RemoveAll" or "CombineImpl" or "RemoveImpl"
            or "GetInvocationList" or "op_Equality" or "op_Inequality" or "GetHashCode" or "Equals";
    }
}
