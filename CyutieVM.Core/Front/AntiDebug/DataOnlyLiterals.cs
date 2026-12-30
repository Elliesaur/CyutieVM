using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Front.Cil.Patterns;
using CyutieVM.Core.Front.Cil;

namespace CyutieVM.Core.Front.AntiDebug;

/// <summary>Finds the literals of a module whose value only ever reaches data.</summary>
internal sealed class DataOnlyLiterals
{
    private static readonly HashSet<ElementType> Primitives =
    [
        ElementType.I1, ElementType.U1, ElementType.I2, ElementType.U2, ElementType.I4, ElementType.U4,
        ElementType.I8, ElementType.U8, ElementType.R4, ElementType.R8, ElementType.Char
    ];

    private readonly ModuleDefinition _module;
    private readonly IReadOnlySet<MethodDefinition> _skipped;
    private readonly Dictionary<MethodDefinition, StackProducers> _bodies = [];
    private readonly Dictionary<object, List<(MethodDefinition Method, CilInstruction Read)>> _reads =
        new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<object> _unsafe = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<MethodDefinition> _escaping = [];

    private DataOnlyLiterals(ModuleDefinition module, IReadOnlySet<MethodDefinition> skipped)
    {
        _module = module;
        _skipped = skipped;
    }

    /// <summary>Gets the literals found in module order.</summary>
    public IReadOnlyList<DataLiteral> Eligible { get; private set; } = [];

    public static DataOnlyLiterals Of(
        ModuleDefinition module, IReadOnlySet<MethodDefinition> skipped, MethodDefinition? entry, bool isLibrary)
    {
        var found = new DataOnlyLiterals(module, skipped);
        found.Index(entry, isLibrary);
        found.Resolve();
        found.Collect();

        return found;
    }

    private void Index(MethodDefinition? entry, bool isLibrary)
    {
        if (entry is not null) _escaping.Add(entry);

        foreach (var type in _module.GetAllTypes())
        {
            var exported = isLibrary && IsExported(type);
            foreach (var field in type.Fields)
                if ((type.IsValueType && !field.IsStatic) || (exported && !field.IsPrivate))
                    _unsafe.Add(field);

            foreach (var method in type.Methods)
            {
                // The framework and other holders of a base type can call a virtual member. A sealed implementation is
                // still virtual.
                if (method.IsVirtual || method.IsAbstract || (exported && !method.IsPrivate))
                    _escaping.Add(method);

                if (method.CilMethodBody is not { } body) continue;

                foreach (var instruction in body.Instructions)
                    Note(method, body, instruction);
            }
        }
    }

    private void Note(MethodDefinition method, CilMethodBody body, CilInstruction instruction)
    {
        switch (instruction.OpCode.Code)
        {
            case CilCode.Ldftn or CilCode.Ldvirtftn when Defined(instruction.Operand) is { } taken:
                _escaping.Add(taken);
                break;
            case CilCode.Call or CilCode.Callvirt or CilCode.Newobj when Defined(instruction.Operand) is { } called:
                Add(called, method, instruction);
                break;
            case CilCode.Ldfld or CilCode.Ldsfld or CilCode.Ldflda or CilCode.Ldsflda
                when Field(instruction.Operand) is { } field:
                Add(field, method, instruction);
                break;
            default:
                if (instruction.IsLdloc() || instruction.OpCode.Code is CilCode.Ldloca or CilCode.Ldloca_S)
                    Add(instruction.GetLocalVariable(body.LocalVariables), method, instruction);
                else if (instruction.IsLdarg() || instruction.OpCode.Code is CilCode.Ldarga or CilCode.Ldarga_S)
                    Add(instruction.GetParameter(method.Parameters), method, instruction);
                break;
        }
    }

    private void Add(object slot, MethodDefinition method, CilInstruction read)
    {
        if (!_reads.TryGetValue(slot, out var reads)) _reads[slot] = reads = [];

        reads.Add((method, read));
    }

    private void Resolve()
    {
        foreach (var method in _escaping) _unsafe.Add(method);

        var changed = true;
        while (changed)
        {
            changed = false;
            foreach (var (slot, reads) in _reads)
            {
                if (_unsafe.Contains(slot)) continue;

                foreach (var (method, read) in reads)
                {
                    if (Read(method, read)) continue;

                    _unsafe.Add(slot);
                    changed = true;
                    break;
                }
            }
        }
    }

    private void Collect()
    {
        List<DataLiteral> eligible = [];
        foreach (var type in _module.GetAllTypes())
        foreach (var method in type.Methods)
        {
            if (_skipped.Contains(method) || method.CilMethodBody is not { } body) continue;

            foreach (var instruction in body.Instructions)
                if (IsLiteral(instruction) && Flows(method, instruction, []))
                    eligible.Add(new DataLiteral(method, instruction, FollowsNumber(method, instruction)));
        }

        Eligible = eligible;
    }

    private bool FollowsNumber(MethodDefinition method, CilInstruction literal)
    {
        if (literal.OpCode.Code is CilCode.Ldc_R4 or CilCode.Ldc_R8) return false;

        var number = literal;
        while (Uses(method, number) is [var (consumer, depth)])
            switch (consumer.OpCode.Code)
            {
                case CilCode.Conv_I8 or CilCode.Conv_U8:
                    number = consumer;
                    break;
                case CilCode.Add or CilCode.Sub or CilCode.Mul or CilCode.And or CilCode.Or or CilCode.Xor:
                    return depth == 0;
                default:
                    return false;
            }

        return false;
    }

    private bool Read(MethodDefinition method, CilInstruction read)
    {
        return read.OpCode.Code switch
        {
            CilCode.Ldloca or CilCode.Ldloca_S or CilCode.Ldarga or CilCode.Ldarga_S or CilCode.Ldflda or CilCode.Ldsflda =>
                Formatted(method, read),
            _ => Flows(method, read, [])
        };
    }

    private bool Formatted(MethodDefinition method, CilInstruction address)
    {
        if (Uses(method, address) is not { Count: > 0 } uses) return false;

        foreach (var (consumer, depth) in uses)
        {
            if (consumer.OpCode.Code != CilCode.Call || consumer.Operand is not IMethodDescriptor { Signature: { } called } callee)
                return false;
            if (callee.Name != "ToString" || callee.DeclaringType is not { } owner
                || _module.CorLibTypeFactory.FromType(owner) is not { } scalar || !Primitives.Contains(scalar.ElementType))
                return false;
            if (depth != called.ParameterTypes.Count || !Flows(method, consumer, []))
                return false;
        }

        return true;
    }

    private bool Flows(MethodDefinition method, CilInstruction producer, HashSet<CilInstruction> seen)
    {
        if (!seen.Add(producer)) return true;
        if (Uses(method, producer) is not { } uses) return false;

        foreach (var (consumer, depth) in uses)
            if (!Use(method, consumer, depth, seen))
                return false;

        return true;
    }

    private bool Use(MethodDefinition method, CilInstruction consumer, int depth, HashSet<CilInstruction> seen)
    {
        var body = method.CilMethodBody!;
        switch (consumer.OpCode.Code)
        {
            case CilCode.Add or CilCode.Sub or CilCode.Mul or CilCode.And or CilCode.Or or CilCode.Xor or CilCode.Shl
                or CilCode.Shr or CilCode.Shr_Un or CilCode.Neg or CilCode.Not or CilCode.Conv_I1 or CilCode.Conv_I2
                or CilCode.Conv_I4 or CilCode.Conv_I8 or CilCode.Conv_U1 or CilCode.Conv_U2 or CilCode.Conv_U4
                or CilCode.Conv_U8 or CilCode.Conv_R4 or CilCode.Conv_R8 or CilCode.Conv_R_Un or CilCode.Dup
                or CilCode.Box:
                return Flows(method, consumer, seen);
            case CilCode.Div or CilCode.Div_Un or CilCode.Rem or CilCode.Rem_Un:
                return depth != 0 && Flows(method, consumer, seen);
            case CilCode.Pop:
                return true;
            case CilCode.Ret:
                return !_unsafe.Contains(method);
            case CilCode.Stsfld:
                return Field(consumer.Operand) is { } staticField && !_unsafe.Contains(staticField);
            case CilCode.Stfld:
                return depth == 0 && Field(consumer.Operand) is { } field && !_unsafe.Contains(field);
            case CilCode.Call or CilCode.Callvirt or CilCode.Newobj:
                return Call(method, consumer, depth, seen);
            case CilCode.Stelem_Ref:
                return depth == 0 && FindArray(method, consumer) is { } array && IsJoined(method, array, seen);
            default:
                if (consumer.IsStloc()) return !_unsafe.Contains(consumer.GetLocalVariable(body.LocalVariables));
                if (consumer.IsStarg()) return !_unsafe.Contains(consumer.GetParameter(method.Parameters));

                return false;
        }
    }

    private bool Call(MethodDefinition method, CilInstruction call, int depth, HashSet<CilInstruction> seen)
    {
        if (call.Operand is not IMethodDescriptor { Signature: { } signature } callee) return false;

        var hasThis = signature.HasThis && call.OpCode.Code != CilCode.Newobj;
        var count = signature.ParameterTypes.Count + (hasThis ? 1 : 0);
        var argument = count - 1 - depth;

        if (Defined(callee) is { } defined)
        {
            if (hasThis && argument == 0) return false;
            if (call.OpCode.Code == CilCode.Callvirt && _escaping.Contains(defined)) return false;
            if (defined.CilMethodBody is null) return false;

            var index = argument - (hasThis ? 1 : 0);

            return index >= 0 && index < defined.Parameters.Count && !_unsafe.Contains(defined.Parameters[index]);
        }

        var owner = callee.DeclaringType;
        var name = callee.Name?.Value;
        var handler = owner?.IsTypeOf("System.Runtime.CompilerServices", "DefaultInterpolatedStringHandler") == true;
        if (hasThis && argument == 0 && !handler) return false;

        if (owner?.IsTypeOf("System", "Console") == true) return name is "Write" or "WriteLine";
        if ((owner?.IsTypeOf("System", "String") == true && name is "Concat" or "Format")
            || (owner?.IsTypeOf("System", "Convert") == true && name == "ToString")
            || owner?.IsTypeOf("System", "Math") == true
            || owner?.IsTypeOf("System", "MathF") == true)
            return Flows(method, call, seen);

        // A width or a format after the value is no data.
        if (handler && name is "AppendFormatted" or "AppendLiteral" && argument == 1)
            return Interpolated(method, call, count, seen);

        return false;
    }

    // The parts of a longer text are stored in an array first.
    private CilInstruction? FindArray(MethodDefinition method, CilInstruction store)
    {
        var array = Producers(method).Find(store, 2);
        while (array is { OpCode.Code: CilCode.Dup }) array = Producers(method).Find(array, 0);

        return array is { OpCode.Code: CilCode.Newarr } ? array : null;
    }

    private bool IsJoined(MethodDefinition method, CilInstruction array, HashSet<CilInstruction> seen)
    {
        if (Uses(method, array) is not { } uses) return false;

        foreach (var (consumer, depth) in uses)
        {
            var joined = consumer.OpCode.Code switch
            {
                CilCode.Dup => IsJoined(method, consumer, seen),
                CilCode.Stelem_Ref => depth == 2,
                CilCode.Call => Call(method, consumer, depth, seen),
                _ => false
            };
            if (!joined) return false;
        }

        return true;
    }

    private bool Interpolated(MethodDefinition method, CilInstruction append, int count, HashSet<CilInstruction> seen)
    {
        var body = method.CilMethodBody!;
        if (Producers(method).Find(append, count - 1) is not { } receiver
            || receiver.OpCode.Code is not (CilCode.Ldloca or CilCode.Ldloca_S))
            return false;

        var handler = receiver.GetLocalVariable(body.LocalVariables);
        foreach (var instruction in body.Instructions)
        {
            if (instruction.OpCode.Code is not (CilCode.Call or CilCode.Callvirt)
                || instruction.Operand is not IMethodDescriptor { Name.Value: "ToStringAndClear" })
                continue;
            if (Producers(method).Find(instruction, 0) is not { } owner
                || owner.OpCode.Code is not (CilCode.Ldloca or CilCode.Ldloca_S)
                || !ReferenceEquals(owner.GetLocalVariable(body.LocalVariables), handler))
                continue;
            if (!Flows(method, instruction, seen)) return false;
        }

        return true;
    }

    private IReadOnlyList<StackUse>? Uses(MethodDefinition method, CilInstruction producer)
    {
        return Producers(method).Consumers(producer);
    }

    private StackProducers Producers(MethodDefinition method)
    {
        if (!_bodies.TryGetValue(method, out var producers))
            _bodies[method] = producers = LiftedBody.Of(method.CilMethodBody!).Stack;

        return producers;
    }

    private MethodDefinition? Defined(object? operand)
    {
        if (operand is not IMethodDescriptor descriptor) return null;

        var definition = descriptor as MethodDefinition;
        if (definition is null && descriptor is MethodSpecification { Method: { } generic })
            definition = generic as MethodDefinition ?? (generic.TryResolve(_module.RuntimeContext, out var resolved) ? resolved : null);
        if (definition is null && descriptor is MemberReference member)
            definition = member.TryResolve(_module.RuntimeContext, out var resolved) ? resolved as MethodDefinition : null;

        return definition is not null && ReferenceEquals(definition.DeclaringModule, _module) ? definition : null;
    }

    private FieldDefinition? Field(object? operand)
    {
        var definition = operand switch
        {
            FieldDefinition field => field,
            MemberReference member => member.TryResolve(_module.RuntimeContext, out var resolved) ? resolved as FieldDefinition : null,
            _ => null
        };

        return definition is not null && ReferenceEquals(definition.DeclaringModule, _module) ? definition : null;
    }

    private static bool IsLiteral(CilInstruction instruction)
    {
        if (instruction.IsLdcI4() || instruction.OpCode.Code == CilCode.Ldc_I8) return true;

        // Negative zero is left out because adding zero to it gives positive zero.
        return instruction.OpCode.Code switch
        {
            CilCode.Ldc_R8 => instruction.Operand is double value && !(value == 0 && double.IsNegative(value)),
            CilCode.Ldc_R4 => instruction.Operand is float value && !(value == 0 && float.IsNegative(value)),
            _ => false
        };
    }

    private static bool IsExported(TypeDefinition type)
    {
        for (var at = type; at is not null; at = at.DeclaringType)
            if (!(at.IsPublic || at.IsNestedPublic || at.IsNestedFamily || at.IsNestedFamilyOrAssembly))
                return false;

        return true;
    }
}
