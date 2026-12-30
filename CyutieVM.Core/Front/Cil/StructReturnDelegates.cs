using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Front.Reflection;
using CyutieVM.Core.Front.Structs;

namespace CyutieVM.Core.Front.Cil;

/// <summary>
///     Replaces delegate types that return a program struct with ones that return through a managed pointer.
/// </summary>
internal sealed class StructReturnDelegates
{
    private readonly ModuleDefinition _module;
    private readonly bool _exported;
    private readonly List<DelegateReplacement> _replaced = [];
    private readonly Dictionary<MethodDefinition, MethodDefinition> _wrappers = new(ReferenceEqualityComparer.Instance);
    private TypeDefinition? _holder;

    private StructReturnDelegates(ModuleDefinition module, bool exported)
    {
        _module = module;
        _exported = exported;
    }

    public static void Run(ModuleDefinition module, bool exported = false)
    {
        new StructReturnDelegates(module, exported).Run();
    }

    private void Run()
    {
        List<MethodDefinition> methods = [.. _module.GetAllTypes().SelectMany(type => type.Methods)];
        List<TypeDefinition> types = [.. _module.GetAllTypes()];

        List<TypeSignature> found = [];
        foreach (var method in methods)
        {
            if (method.CilMethodBody is not { } body) continue;

            foreach (var instruction in body.Instructions)
                if (DelegateOf(instruction) is { } type
                    && Returns(type, out _)
                    && !found.Any(one => SignatureComparer.Default.Equals(one, type)))
                    found.Add(type);
        }

        List<TypeSignature> surface = _exported ? FindExportedSignatures() : [];
        foreach (var type in found)
            if (Returns(type, out var invoke) && !Exposed(surface, type) && CanReplace(methods, type, invoke))
                Add(type, invoke);

        if (_replaced.Count == 0) return;

        foreach (var method in methods)
            RewriteBody(method);

        foreach (var type in types)
            RewriteDeclarations(type);
    }

    private List<TypeSignature> FindExportedSignatures()
    {
        List<TypeSignature> named = [];
        foreach (var type in _module.GetAllTypes())
        {
            if (!Visible(type)) continue;

            if (type.BaseType is TypeSpecification { Signature: { } baseSignature }) named.Add(baseSignature);

            foreach (var implementation in type.Interfaces)
                if (implementation.Interface is TypeSpecification { Signature: { } contract })
                    named.Add(contract);

            foreach (var field in type.Fields)
                if ((field.IsPublic || field.IsFamily || field.IsFamilyOrAssembly) && field.Signature is { } fieldSignature)
                    named.Add(fieldSignature.FieldType);

            foreach (var method in type.Methods)
            {
                if (!(method.IsPublic || method.IsFamily || method.IsFamilyOrAssembly) || method.Signature is not { } signature)
                    continue;

                named.Add(signature.ReturnType);
                named.AddRange(signature.ParameterTypes);
            }
        }

        return named;
    }

    private static bool Visible(TypeDefinition type)
    {
        return type.IsPublic || type.IsNestedPublic || type.IsNestedFamily || type.IsNestedFamilyOrAssembly;
    }

    private bool Exposed(List<TypeSignature> surface, TypeSignature type)
    {
        return _exported && surface.Any(named => Mentions(named, type));
    }

    private static bool Mentions(TypeSignature signature, TypeSignature type)
    {
        if (SignatureComparer.Default.Equals(signature, type)) return true;

        return signature switch
        {
            GenericInstanceTypeSignature generic => generic.TypeArguments.Any(argument => Mentions(argument, type)),
            TypeSpecificationSignature wrapper => Mentions(wrapper.BaseType, type),
            _ => false
        };
    }

    private static TypeSignature? DelegateOf(CilInstruction instruction)
    {
        if (instruction.OpCode.Code is not (CilCode.Newobj or CilCode.Callvirt)
            || instruction.Operand is not IMethodDescriptor method)
            return null;

        var wanted = instruction.OpCode.Code == CilCode.Newobj
            ? DelegateShape.IsDelegateConstructor(method)
            : method.Name?.ToString() == DelegateShape.InvokeName;
        if (!wanted) return null;

        return method.DeclaringType switch
        {
            TypeSpecification { Signature: { } signature } => signature,
            TypeDefinition definition => definition.ToTypeSignature(),
            _ => null
        };
    }

    private static bool Returns(TypeSignature type, out MethodSignature invoke)
    {
        invoke = null!;
        if (!PassedDelegates.IsDelegate(type) || PassedDelegates.InvokeOf(type) is not { } signature) return false;

        invoke = signature;

        return StructFieldAccess.StructReturnNeedsBuffer(signature.ReturnType);
    }

    private bool CanReplace(IReadOnlyList<MethodDefinition> methods, TypeSignature type, MethodSignature invoke)
    {
        foreach (var method in methods)
        {
            if (method.CilMethodBody is not { } body) continue;

            for (var at = 0; at < body.Instructions.Count; at++)
            {
                var instruction = body.Instructions[at];
                if (instruction.OpCode.Code != CilCode.Newobj
                    || DelegateOf(instruction) is not { } made
                    || !SignatureComparer.Default.Equals(made, type))
                    continue;

                if (at == 0
                    || body.Instructions[at - 1] is not { OpCode.Code: CilCode.Ldftn, Operand: MethodDefinition target }
                    || !CanWrap(target, invoke))
                    return false;
            }
        }

        return true;
    }

    private bool CanWrap(MethodDefinition target, MethodSignature invoke)
    {
        return target.Signature is { } signature
               && !target.IsAbstract
               && target.GenericParameters.Count == 0
               && target.DeclaringType is { IsValueType: false, GenericParameters.Count: 0 }
               && ReferenceEquals(target.DeclaringModule, _module)
               && SignatureComparer.Default.Equals(signature.ReturnType, invoke.ReturnType);
    }

    private void Add(TypeSignature type, MethodSignature invoke)
    {
        var index = _replaced.Count;
        var nothing = _module.CorLibTypeFactory.Void;

        var created = new TypeDefinition(
            null,
            $"ResultDelegate{index}",
            TypeAttributes.NotPublic | TypeAttributes.Sealed,
            _module.DefaultImporter.ImportType(typeof(MulticastDelegate)));

        var constructor = new MethodDefinition(
            ".ctor",
            MethodAttributes.Public | MethodAttributes.HideBySig | MethodAttributes.SpecialName
            | MethodAttributes.RuntimeSpecialName,
            MethodSignature.CreateInstance(
                nothing, new TypeSignature[] { _module.CorLibTypeFactory.Object, _module.CorLibTypeFactory.IntPtr }));
        constructor.ImplAttributes = MethodImplAttributes.Runtime;
        created.Methods.Add(constructor);

        List<TypeSignature> parameters = [.. invoke.ParameterTypes, new ByReferenceTypeSignature(invoke.ReturnType)];
        var result = new MethodDefinition(
            DelegateShape.InvokeName,
            MethodAttributes.Public | MethodAttributes.HideBySig | MethodAttributes.NewSlot | MethodAttributes.Virtual,
            MethodSignature.CreateInstance(nothing, parameters.ToArray()));
        result.ImplAttributes = MethodImplAttributes.Runtime;
        created.Methods.Add(result);
        _module.TopLevelTypes.Add(created);
        if (created.MetadataToken.Rid == 0) _module.TokenAllocator.AssignNextAvailableToken(created);

        _replaced.Add(new DelegateReplacement(type, created, constructor, Caller(index, created, result, invoke)));
    }

    private MethodDefinition Caller(
        int index, TypeDefinition created, MethodDefinition returned, MethodSignature invoke)
    {
        List<TypeSignature> parameters = [created.ToTypeSignature(), .. invoke.ParameterTypes];
        var caller = new MethodDefinition(
            $"Call{index}",
            MethodAttributes.Public | MethodAttributes.Static | MethodAttributes.HideBySig,
            MethodSignature.CreateStatic(invoke.ReturnType, parameters.ToArray()));
        var body = new CilMethodBody();
        caller.CilMethodBody = body;
        var result = new CilLocalVariable(invoke.ReturnType);
        body.LocalVariables.Add(result);

        var il = body.Instructions;
        il.Add(CilOpCodes.Ldloca, result);
        il.Add(CilOpCodes.Initobj, invoke.ReturnType.ToTypeDefOrRef());
        foreach (var parameter in caller.Parameters)
            il.Add(CilOpCodes.Ldarg, parameter);

        il.Add(CilOpCodes.Ldloca, result);
        il.Add(CilOpCodes.Callvirt, returned);
        il.Add(CilOpCodes.Ldloc, result);
        il.Add(CilOpCodes.Ret);
        Holder().Methods.Add(caller);

        return caller;
    }

    private TypeDefinition Holder()
    {
        if (_holder is not null) return _holder;

        _holder = new TypeDefinition(
            null,
            "StructResultCalls",
            TypeAttributes.NotPublic | TypeAttributes.Abstract | TypeAttributes.Sealed,
            _module.CorLibTypeFactory.Object.Type);
        _module.TopLevelTypes.Add(_holder);
        if (_holder.MetadataToken.Rid == 0) _module.TokenAllocator.AssignNextAvailableToken(_holder);

        return _holder;
    }

    private MethodDefinition WrapperOf(MethodDefinition target)
    {
        if (_wrappers.TryGetValue(target, out var known)) return known;

        var signature = target.Signature!;
        List<TypeSignature> parameters = [.. signature.ParameterTypes, new ByReferenceTypeSignature(signature.ReturnType)];
        var wrapper = new MethodDefinition(
            $"{target.Name}Result{_wrappers.Count}",
            MethodAttributes.Assembly | MethodAttributes.HideBySig | (target.IsStatic ? MethodAttributes.Static : 0),
            target.IsStatic
                ? MethodSignature.CreateStatic(_module.CorLibTypeFactory.Void, parameters.ToArray())
                : MethodSignature.CreateInstance(_module.CorLibTypeFactory.Void, parameters.ToArray()));
        var body = new CilMethodBody();
        wrapper.CilMethodBody = body;
        var result = new CilLocalVariable(signature.ReturnType);
        body.LocalVariables.Add(result);

        var il = body.Instructions;
        if (!target.IsStatic) il.Add(CilOpCodes.Ldarg_0);

        var last = wrapper.Parameters.Count - 1;
        for (var at = 0; at < last; at++)
            il.Add(CilOpCodes.Ldarg, wrapper.Parameters[at]);

        il.Add(CilOpCodes.Call, target);
        il.Add(CilOpCodes.Stloc, result);
        il.Add(CilOpCodes.Ldarg, wrapper.Parameters[last]);
        il.Add(CilOpCodes.Ldloc, result);
        il.Add(CilOpCodes.Stobj, signature.ReturnType.ToTypeDefOrRef());
        il.Add(CilOpCodes.Ret);
        target.DeclaringType!.Methods.Add(wrapper);
        _wrappers[target] = wrapper;

        return wrapper;
    }

    private void RewriteBody(MethodDefinition method)
    {
        if (method.CilMethodBody is not { } body) return;

        foreach (var local in body.LocalVariables)
        {
            var mapped = Map(local.VariableType);
            if (!ReferenceEquals(mapped, local.VariableType)) local.VariableType = mapped;
        }

        for (var at = 0; at < body.Instructions.Count; at++)
        {
            var instruction = body.Instructions[at];
            if (DelegateOf(instruction) is { } type && ReplacedFor(type) is { } replaced)
            {
                if (instruction.OpCode.Code == CilCode.Newobj)
                {
                    var pointed = body.Instructions[at - 1];
                    pointed.Operand = WrapperOf((MethodDefinition)pointed.Operand!);
                    instruction.Operand = replaced.Constructor;
                }
                else
                {
                    instruction.OpCode = CilOpCodes.Call;
                    instruction.Operand = replaced.Caller;
                }

                continue;
            }

            if (Rebound(instruction.Operand) is { } operand) instruction.Operand = operand;
        }
    }

    private void RewriteDeclarations(TypeDefinition type)
    {
        foreach (var field in type.Fields)
            if (field.Signature is { } fieldSignature
                && Map(fieldSignature.FieldType) is var fieldMapped
                && !ReferenceEquals(fieldMapped, fieldSignature.FieldType))
                field.Signature = new FieldSignature(fieldSignature.Attributes, fieldMapped);

        foreach (var method in type.Methods)
        {
            if (method.Signature is not { } signature) continue;

            var changed = false;
            var returned = Map(signature.ReturnType);
            if (!ReferenceEquals(returned, signature.ReturnType))
            {
                signature.ReturnType = returned;
                changed = true;
            }

            for (var at = 0; at < signature.ParameterTypes.Count; at++)
            {
                var mapped = Map(signature.ParameterTypes[at]);
                if (ReferenceEquals(mapped, signature.ParameterTypes[at])) continue;

                signature.ParameterTypes[at] = mapped;
                changed = true;
            }

            if (changed) method.Parameters.PullUpdatesFromMethodSignature();
        }
    }

    private DelegateReplacement? ReplacedFor(TypeSignature type)
    {
        foreach (var replaced in _replaced)
            if (SignatureComparer.Default.Equals(replaced.Original, type))
                return replaced;

        return null;
    }

    private TypeSignature Map(TypeSignature signature)
    {
        if (ReplacedFor(signature) is { } replaced) return replaced.Replacement.ToTypeSignature();

        switch (signature)
        {
            case GenericInstanceTypeSignature generic:
                var differs = false;
                List<TypeSignature> arguments = [];
                foreach (var argument in generic.TypeArguments)
                {
                    var mapped = Map(argument);
                    differs |= !ReferenceEquals(mapped, argument);
                    arguments.Add(mapped);
                }

                return differs ? new GenericInstanceTypeSignature(generic.GenericType, generic.IsValueType, [.. arguments]) : generic;

            case SzArrayTypeSignature array:
                var element = Map(array.BaseType);

                return ReferenceEquals(element, array.BaseType) ? array : new SzArrayTypeSignature(element);

            case ByReferenceTypeSignature reference:
                var target = Map(reference.BaseType);

                return ReferenceEquals(target, reference.BaseType) ? reference : new ByReferenceTypeSignature(target);

            default:
                return signature;
        }
    }

    private object? Rebound(object? operand)
    {
        switch (operand)
        {
            case TypeSpecification { Signature: { } signature }:
                var mapped = Map(signature);

                return ReferenceEquals(mapped, signature) ? null : Define(mapped);

            case MemberReference { Parent: TypeSpecification { Signature: { } parent } } reference:
                var owner = Map(parent);

                return ReferenceEquals(owner, parent)
                    ? null
                    : new MemberReference(Define(owner), reference.Name, reference.Signature as MemberSignature);

            case MethodSpecification { Method: { } method, Signature: { } generic }:
                var replaced = method is MemberReference ? Rebound(method) as IMethodDefOrRef : null;
                var changed = false;
                List<TypeSignature> arguments = [];
                foreach (var argument in generic.TypeArguments)
                {
                    var one = Map(argument);
                    changed |= !ReferenceEquals(one, argument);
                    arguments.Add(one);
                }

                return replaced is null && !changed
                    ? null
                    : new MethodSpecification(replaced ?? method, new GenericInstanceMethodSignature(arguments));

            default:
                return null;
        }
    }

    private static ITypeDefOrRef Define(TypeSignature signature)
    {
        return signature is TypeDefOrRefSignature { Type: { } type } ? type : signature.ToTypeDefOrRef();
    }

    private sealed class DelegateReplacement
    {
        public DelegateReplacement(TypeSignature original, TypeDefinition replacement, MethodDefinition constructor, MethodDefinition caller)
        {
            Original = original;
            Replacement = replacement;
            Constructor = constructor;
            Caller = caller;
        }

        public TypeSignature Original { get; }

        public TypeDefinition Replacement { get; }

        public MethodDefinition Constructor { get; }

        public MethodDefinition Caller { get; }
    }
}
