using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Metadata.Extensions;
using Echo.DataFlow;

namespace CyutieVM.Core.Front.Cil;

internal sealed class StackProducers
{
    private readonly Dictionary<CilInstruction, DataFlowNode<CilInstruction>> _nodes = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<CilInstruction, int> _positions = new(ReferenceEqualityComparer.Instance);
    private int _counted = -1;
    private bool _followed;

    private StackProducers(CilMethodBody body)
    {
        Body = body;
    }

    public CilMethodBody Body { get; }

    public static StackProducers For(CilMethodBody body)
    {
        return new StackProducers(body);
    }

    public void Invalidate()
    {
        _counted = -1;
    }

    /// <summary>
    ///     Returns the instruction that made the value <paramref name="depth" /> places below the top before an
    ///     instruction runs.
    /// </summary>
    public CilInstruction? Find(CilInstruction instruction, int depth)
    {
        if (!Follow() || !_nodes.TryGetValue(instruction, out var node)) return null;

        for (var hops = 0; hops <= _nodes.Count; hops++)
        {
            var index = node.StackDependencies.Count - 1 - depth;
            if (index < 0) return null;

            DataFlowNode<CilInstruction>? source = null;
            foreach (var data in node.StackDependencies[index])
            {
                if (source is not null && !ReferenceEquals(source, data.Node)) return null;

                source = data.Node;
            }

            if (source is null || source.IsExternal || source.Instruction is not { } producer) return null;
            if (producer.OpCode.Code != CilCode.Dup) return producer;

            node = source;
            depth = 0;
        }

        return null;
    }

    /// <summary>
    ///     Determines whether the value <paramref name="depth" /> places below the top is on every path an upper
    ///     <c>dup</c> copy that nothing else takes.
    /// </summary>
    public bool TakesSoleUpperCopy(CilInstruction consumer, int depth)
    {
        return SoleUpperCopy(consumer, depth) is not null;
    }

    /// <summary>
    ///     Returns the <c>dup</c> whose upper copy only this instruction takes at <paramref name="depth" /> on every
    ///     path or <c>null</c> otherwise.
    /// </summary>
    public CilInstruction? SoleUpperCopy(CilInstruction consumer, int depth)
    {
        if (!Follow() || !_nodes.TryGetValue(consumer, out var node)) return null;

        var index = node.StackDependencies.Count - 1 - depth;
        if (index < 0) return null;

        var sources = node.StackDependencies[index].ToList();
        if (sources.Count == 0 || !sources.All(IsUpperCopy)
                               || sources.Select(source => source.Node).Distinct().Count() != 1)
            return null;

        var duplicate = sources[0].Node;
        var alone = duplicate.GetDependants().All(dependant => ReferenceEquals(dependant, node)
                                                               || !dependant.StackDependencies.Any(slot =>
                                                                   slot.Any(source =>
                                                                       ReferenceEquals(source.Node, duplicate)
                                                                       && IsUpperCopy(source))));

        return alone && !duplicate.IsExternal ? duplicate.Instruction : null;
    }

    public CilInstruction? Find(int at, int depth)
    {
        return Find(Body.Instructions[at], depth);
    }

    /// <summary>
    ///     Returns the load of a local or argument address at <paramref name="depth" /> that nothing else reads or
    ///     <c>null</c>.
    /// </summary>
    public CilInstruction? FindSoleAddress(CilInstruction instruction, int depth)
    {
        return Find(instruction, depth) is
               {
                   OpCode.Code: CilCode.Ldloca or CilCode.Ldloca_S or CilCode.Ldarga or CilCode.Ldarga_S
               } address
               && Consumers(address) is [_]
            ? address
            : null;
    }

    /// <summary>
    ///     Returns one possible producer per path of the value at <paramref name="depth" /> or <c>null</c> if the body
    ///     is not read there.
    /// </summary>
    public IReadOnlyList<CilInstruction>? Producers(CilInstruction instruction, int depth)
    {
        if (!Follow() || !_nodes.TryGetValue(instruction, out var node)) return null;

        var index = node.StackDependencies.Count - 1 - depth;
        if (index < 0) return null;

        List<CilInstruction> producers = [];
        foreach (var data in node.StackDependencies[index])
            if (!data.Node.IsExternal && data.Node.Instruction is { } producer)
                producers.Add(producer);

        return producers;
    }

    /// <summary>
    ///     Like <c>Producers</c> but follows each <c>dup</c> to what it copied. Returns <c>null</c> if a source is not
    ///     found.
    /// </summary>
    public IReadOnlyList<CilInstruction>? Sources(CilInstruction instruction, int depth)
    {
        List<CilInstruction> sources = [];

        return Gather(instruction, depth, sources, new HashSet<CilInstruction>(ReferenceEqualityComparer.Instance))
            ? sources
            : null;
    }

    /// <summary>Returns how many values an instruction pops or <c>null</c> if the body is not read there.</summary>
    public int? Pops(CilInstruction instruction)
    {
        return Follow() && _nodes.TryGetValue(instruction, out var node) ? node.StackDependencies.Count : null;
    }

    /// <summary>
    ///     Returns the consumers of a producer's values in body order or <c>null</c> if the body is not read there.
    /// </summary>
    public IReadOnlyList<StackUse>? Consumers(CilInstruction producer)
    {
        if (!Follow() || !_nodes.TryGetValue(producer, out var node)) return null;

        HashSet<DataFlowNode<CilInstruction>> seen = [];
        List<StackUse> uses = [];
        foreach (var dependant in node.GetDependants())
        {
            if (dependant.IsExternal || dependant.Instruction is not { } consumer || !seen.Add(dependant)) continue;

            var count = dependant.StackDependencies.Count;
            for (var index = 0; index < count; index++)
            foreach (var source in dependant.StackDependencies[index])
                if (ReferenceEquals(source.Node, node))
                {
                    uses.Add(new StackUse(consumer, count - 1 - index));
                    break;
                }
        }

        return [.. uses.OrderBy(use => _positions[use.Instruction]).ThenBy(use => use.Depth)];
    }

    /// <summary>
    ///     Returns the first instruction of the code that made the top <paramref name="count" /> values an instruction
    ///     takes.
    /// </summary>
    public CilInstruction? Start(CilInstruction consumer, int count)
    {
        if (!Follow() || !_nodes.TryGetValue(consumer, out var node)) return null;

        var limit = _positions[consumer];
        var first = limit;
        var taken = node.StackDependencies.Count;
        if (count < 0 || count > taken) return null;

        HashSet<DataFlowNode<CilInstruction>> seen = [];
        Stack<DataFlowNode<CilInstruction>> pending = [];
        for (var index = taken - count; index < taken; index++)
        foreach (var source in node.StackDependencies[index])
            pending.Push(source.Node);

        while (pending.Count > 0)
        {
            var made = pending.Pop();
            if (made.IsExternal || made.Instruction is not { } instruction) return null;
            if (!seen.Add(made)) continue;

            var at = _positions[instruction];
            if (at >= limit) return null;

            first = Math.Min(first, at);
            if (instruction.OpCode.Code == CilCode.Dup) continue;

            foreach (var dependency in made.StackDependencies)
            foreach (var source in dependency)
                pending.Push(source.Node);
        }

        return Body.Instructions[first];
    }

    /// <summary>
    ///     Returns how many more values a range of instructions leaves on the stack than it takes from it.
    /// </summary>
    public int? Net(CilInstruction first, CilInstruction last)
    {
        if (!Follow() || !_positions.TryGetValue(first, out var from) || !_positions.TryGetValue(last, out var to))
            return null;

        var net = 0;
        HashSet<(DataFlowNode<CilInstruction>, int)> leaving = [];
        for (var at = from; at <= to; at++)
        {
            if (!_nodes.TryGetValue(Body.Instructions[at], out var node)) continue;

            foreach (var dependency in node.StackDependencies)
            foreach (var source in dependency)
            {
                if (Inside(source.Node, from, to)) continue;

                net--;
                break;
            }

            foreach (var dependant in node.GetDependants())
            {
                if (Inside(dependant, from, to)) continue;

                foreach (var dependency in dependant.StackDependencies)
                foreach (var source in dependency)
                    if (ReferenceEquals(source.Node, node))
                        leaving.Add((node, source.SlotIndex));
            }
        }

        return net + leaving.Count;
    }

    /// <summary>
    ///     Returns the pushed type of an instruction. A <c>ldelem.ref</c> takes the element type of the array it
    ///     indexes.
    /// </summary>
    public TypeSignature? TypeOf(CilInstruction producer)
    {
        if (producer.OpCode.Code != CilCode.Ldelem_Ref) return TypeOf(producer, Body);

        return Find(producer, 1) is { } array && TypeOf(array) is SzArrayTypeSignature { BaseType: var element }
            ? element
            : null;
    }

    public static TypeSignature? TypeOf(CilInstruction producer, CilMethodBody body)
    {
        return producer.OpCode.Code switch
        {
            _ when producer.IsLdloc() => producer.GetLocalVariable(body.LocalVariables).VariableType,
            _ when producer.IsLdarg() && body.Owner is { } owner => producer.GetParameter(owner.Parameters).ParameterType,
            CilCode.Ldfld or CilCode.Ldsfld when producer.Operand is IFieldDescriptor { Signature: { } field } =>
                field.FieldType,
            CilCode.Ldstr when body.Owner?.DeclaringType?.DeclaringModule is { } module => module.CorLibTypeFactory.String,
            CilCode.Newarr when producer.Operand is ITypeDefOrRef element =>
                new SzArrayTypeSignature(element.ToTypeSignature(element is TypeDefinition { IsValueType: true })),
            CilCode.Ldelem or CilCode.Ldobj or CilCode.Unbox_Any or CilCode.Castclass or CilCode.Isinst
                when producer.Operand is ITypeDefOrRef declared =>
                declared.ToTypeSignature(declared is TypeDefinition { IsValueType: true }),
            CilCode.Newobj when producer.Operand is IMethodDescriptor { DeclaringType: TypeSpecification { Signature: { } made } } =>
                made,
            CilCode.Newobj when producer.Operand is IMethodDescriptor { DeclaringType: ITypeDefOrRef made }
                                && made.ResolveDefinition() is { } defined =>
                made.ToTypeSignature(defined.IsValueType),
            CilCode.Call or CilCode.Callvirt
                when producer.Operand is IMethodDescriptor { Signature: { } called } callee =>
                called.ReturnType.InstantiateGenericTypes(GenericContext.FromMethod(callee)),
            _ => null
        };
    }

    // A dup reached again on its own path copies a value already gathered.
    private bool Gather(CilInstruction instruction, int depth, List<CilInstruction> sources,
        HashSet<CilInstruction> copies)
    {
        if (Producers(instruction, depth) is not { Count: > 0 } producers) return false;

        foreach (var producer in producers)
            if (producer.OpCode.Code != CilCode.Dup)
                sources.Add(producer);
            else if (copies.Add(producer) && !Gather(producer, 0, sources, copies))
                return false;

        return true;
    }

    private bool Follow()
    {
        var count = Body.Instructions.Count;
        if (_counted == count) return _followed;

        _counted = count;
        _followed = false;
        _nodes.Clear();
        _positions.Clear();

        DataFlowGraph<CilInstruction>? graph;
        try
        {
            Body.Instructions.CalculateOffsets();
            graph = StackArchitecture.BuildGraph(Body);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return false;
        }

        for (var at = 0; at < count; at++) _positions[Body.Instructions[at]] = at;

        foreach (var node in graph.Nodes)
            if (!node.IsExternal && node.Instruction is { } instruction)
                _nodes[instruction] = node;

        _followed = true;

        return true;
    }

    // A dup leaves the value it read in its first slot and the copy above it in its second.
    private static bool IsUpperCopy(StackDataSource<CilInstruction> source)
    {
        return source.Node.Instruction is { OpCode.Code: CilCode.Dup } && source.SlotIndex == 1;
    }

    private bool Inside(DataFlowNode<CilInstruction> node, int from, int to)
    {
        return !node.IsExternal
               && node.Instruction is { } instruction
               && _positions.TryGetValue(instruction, out var at)
               && at >= from
               && at <= to;
    }
}
