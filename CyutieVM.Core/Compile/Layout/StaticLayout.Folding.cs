using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Front.Metadata;
using CyutieVM.Core.Front.Structs;
using CyutieVM.Core.Values;

namespace CyutieVM.Core.Compile.Layout;

// A static that is written once before any read with a computable value is folded into a constant.
internal sealed partial class StaticLayout
{
    private const string StringBuilderName = "System.Text.StringBuilder";

    private static readonly HashSet<string> InertCollectionNames =
    [
        "System.Collections.Generic.HashSet`1",
        "System.Collections.Generic.List`1",
        "System.Collections.Generic.Dictionary`2"
    ];

    public bool TryFold(FieldDefinition field, out Value constant)
    {
        if (_reads is null) return _foldedStatics.TryGetValue(field, out constant);

        var (found, folded) = _reads.Read(
            sources => sources.Statics.TryFold(field, out var one) ? (true, one) : (false, default(Value)),
            static pair => pair.Item1 ? $"folded {pair.Item2.Tag} {pair.Item2.RawBits()}" : "not folded");
        constant = folded;

        return found;
    }

    // Collects every static a method can write and returns false if that is unknown. A framework call may run any
    // module method and all of them are walked. Writes through reflection or built expressions are missed.
    private static bool TryGetStaticWrites(MethodDefinition root, HashSet<FieldDefinition> written)
    {
        var seen = new HashSet<MethodDefinition>(ReferenceEqualityComparer.Instance) { root };
        var pending = new Stack<MethodDefinition>();
        pending.Push(root);
        bool? everyMethod = null;

        bool WalkEveryMethod()
        {
            if (everyMethod is { } known) return known;

            if (root.DeclaringModule is not { } module || WritesByName(module))
            {
                everyMethod = false;
                return false;
            }

            foreach (var method in module.GetAllTypes().SelectMany(type => type.Methods))
                if (method.CilMethodBody is not null && seen.Add(method))
                    pending.Push(method);

            everyMethod = true;
            return true;
        }

        while (pending.Count > 0)
        {
            if (pending.Pop().CilMethodBody is not { } body)
                return false;

            IList<CilInstruction> instructions = body.Instructions;
            for (var i = 0; i < instructions.Count; i++)
            {
                var ins = instructions[i];
                switch (ins.OpCode.Code)
                {
                    case CilCode.Stsfld or CilCode.Stfld or CilCode.Ldsflda or CilCode.Ldflda
                        when ins.Operand is FieldDefinition { IsStatic: true } target:
                        written.Add(target);
                        break;
                    // Statics of this module's generic types get no cell. Writing one changes no cell.
                    case CilCode.Stsfld or CilCode.Ldsflda when ins.Operand is MemberReference
                    {
                        Parent: TypeSpecification
                        {
                            Signature: GenericInstanceTypeSignature { GenericType: TypeDefinition }
                        }
                    }:
                        break;
                    // This write cannot be matched to a field of the module and the whole module loses its cells.
                    case CilCode.Stsfld or CilCode.Ldsflda
                        when ins.Operand is IFieldDescriptor field && NamesModuleType(field.DeclaringType):
                        return false;
                    case CilCode.Calli:
                        return false;
                    // jmp can reach any method like a call. The walk gives up on it.
                    case CilCode.Jmp:
                        return false;
                    // A delegate constructor runs nothing. Its method is walked at the ldftn that loads it.
                    case CilCode.Newobj when ins.Operand is IMethodDescriptor made
                                             && DelegateShape.IsDelegateConstructor(made):
                        break;
                    // A virtual dispatch may run any override in the program.
                    case CilCode.Callvirt or CilCode.Ldvirtftn
                        when OwnDefinitions.FindMethod(ins.Operand) is { IsVirtual: true }:
                        if (!WalkEveryMethod()) return false;
                        break;
                    case CilCode.Call or CilCode.Callvirt or CilCode.Newobj or CilCode.Ldftn or CilCode.Ldvirtftn
                        when OwnDefinitions.FindMethod(ins.Operand) is { } callee
                             && ReferenceEquals(callee.DeclaringModule, root.DeclaringModule):
                        if (seen.Add(callee))
                            pending.Push(callee);
                        break;
                    // This case must come before the catch-all below.
                    case CilCode.Call when IsAttributableArrayLiteralInit(instructions, i):
                        break;
                    // A framework member that may run the module's code.
                    case CilCode.Call or CilCode.Callvirt or CilCode.Newobj or CilCode.Ldftn or CilCode.Ldvirtftn
                        when ins.Operand is not IMethodDescriptor target
                             || !NamesNoModuleType(
                                 target, ins.OpCode.Code == CilCode.Newobj || target.Name?.Value == ".ctor"):
                        if (ins.Operand is not IMethodDescriptor || !WalkEveryMethod()) return false;
                        break;
                }
            }
        }

        return true;
    }

    // Determines whether the module uses reflection, a built expression, an activator or a delegate by name. Any of
    // these can store to a static without a field instruction.
    private static bool WritesByName(ModuleDefinition module)
    {
        foreach (var type in module.GetAllTypes())
        foreach (var method in type.Methods)
        {
            if (method.CilMethodBody is not { } body) continue;

            foreach (var ins in body.Instructions)
                if (ins.Operand is IMethodDescriptor { DeclaringType: { } declaring } named
                    && IsByName(declaring, named))
                    return true;
        }

        return false;
    }

    private static bool IsByName(ITypeDescriptor declaring, IMethodDescriptor named)
    {
        var space = declaring.Namespace ?? string.Empty;
        if (space.StartsWith("System.Reflection", StringComparison.Ordinal)
            || space.StartsWith("System.Linq.Expressions", StringComparison.Ordinal))
            return true;

        return declaring.IsTypeOf("System", "Activator")
               || (declaring.IsTypeOf("System", "Delegate") && named.Name?.Value is "CreateDelegate" or "DynamicInvoke")
               || (declaring.IsTypeOf("System", "Type") && named.Name?.Value is "InvokeMember");
    }

    private static bool IsInertType(ITypeDescriptor? type)
    {
        switch (type)
        {
            case null:
                return false;
            case TypeSpecification { Signature: { } specified }:
                return IsInertType(specified);
            case ByReferenceTypeSignature reference:
                return IsInertType(reference.BaseType);
            case GenericParameterSignature:
                return true;
            case GenericInstanceTypeSignature generic:
                return InertCollectionNames.Contains(generic.GenericType.FullName)
                       && generic.TypeArguments.All(IsInertType);
        }

        if (CorLibScalars.ElementTypeOf(type) is { } kind)
            return kind is ElementType.String or ElementType.Void || CorLibScalars.Of(kind) is not null;

        return type.FullName == StringBuilderName;
    }

    private static Dictionary<FieldDefinition, Value> FoldImmutableStatics(ModuleDefinition module)
    {
        var stores = NewFieldMap<int>();
        var addressTaken = new HashSet<FieldDefinition>(ReferenceEqualityComparer.Instance);

        foreach (var type in module.GetAllTypes())
        foreach (var method in type.Methods)
        {
            if (method.CilMethodBody is not { } body)
                continue;
            foreach (var ins in body.Instructions)
            {
                // ECMA-335 allows stfld, ldfld and ldflda on a static field.
                if (ins.OpCode.Code is not (CilCode.Stsfld or CilCode.Ldsflda
                    or CilCode.Stfld or CilCode.Ldfld or CilCode.Ldflda))
                    continue;
                switch (ins.Operand)
                {
                    case FieldDefinition { IsStatic: true } target
                        when ins.OpCode.Code is CilCode.Stsfld or CilCode.Stfld:
                        stores[target] = stores.GetValueOrDefault(target) + 1;
                        break;
                    case FieldDefinition { IsStatic: true } target
                        when ins.OpCode.Code is CilCode.Ldsflda or CilCode.Ldflda:
                        addressTaken.Add(target);
                        break;
                    case FieldDefinition:
                        break;
                    // This write may target this module and cannot be matched to a field. All folding is abandoned.
                    case IFieldDescriptor { DeclaringType: TypeDefinition or TypeSpecification }
                        when ins.OpCode.Code is CilCode.Stsfld or CilCode.Ldsflda:
                        return NewFieldMap<Value>();
                }
            }
        }

        var folded = NewFieldMap<Value>();
        foreach (var type in module.GetAllTypes())
        {
            if (type.GenericParameters.Count > 0)
                continue;
            var cctor = type.GetStaticConstructor();
            if (cctor?.CilMethodBody is not { } body)
                continue;
            if (!TryReadConstantStores(type, body, out var constants))
                continue;

            foreach (var (field, constant) in constants)
                if (IsFoldable(field) && !addressTaken.Contains(field) && stores.GetValueOrDefault(field) == 1)
                    folded[field] = constant;
        }

        return folded;
    }

    private static bool TryReadConstantStores(TypeDefinition type, CilMethodBody body,
        out Dictionary<FieldDefinition, Value> constants)
    {
        constants = NewFieldMap<Value>();
        if (body.ExceptionHandlers.Count > 0)
            return false;

        Value? pending = null;
        IList<CilInstruction> instructions = body.Instructions;
        for (var i = 0; i < instructions.Count; i++)
        {
            var ins = instructions[i];
            if (ins.OpCode.Code == CilCode.Nop)
                continue;

            if (TryConstantPush(ins, out var pushed))
            {
                if (pending is not null)
                    return false;
                pending = pushed;
                continue;
            }

            if (ins.OpCode.Code == CilCode.Stsfld)
            {
                if (pending is not { } constant
                    || ins.Operand is not FieldDefinition field
                    || !ReferenceEquals(field.DeclaringType, type)
                    || !constants.TryAdd(field, constant))
                    return false;
                pending = null;
                continue;
            }

            // Only a final ret is allowed because this reading does not model unreachable code.
            if (ins.OpCode.Code == CilCode.Ret && i == instructions.Count - 1)
                continue;

            return false;
        }

        return pending is null;
    }

    private static bool TryConstantPush(CilInstruction ins, out Value constant)
    {
        if (ins.IsLdcI4())
        {
            constant = Value.I64(Convert.ToInt64(ins.GetLdcI4Constant()));
            return true;
        }

        if (ins.OpCode.Code is CilCode.Ldc_I8 && ins.Operand is long i8)
        {
            constant = Value.I64(i8);
            return true;
        }

        constant = default;
        return false;
    }

    private static bool IsFoldable(FieldDefinition field)
    {
        return field is { IsStatic: true, IsLiteral: false, HasFieldRva: false }
               && !FrameworkTypes.IsThreadStatic(field)
               && field.Signature is { } signature
               && CorLibScalars.Of(signature.FieldType) is { IsFloat: false, IsNative: false };
    }
}
