using AsmResolver.DotNet;
using AsmResolver.DotNet.Cloning;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Compile.Injection;
using CyutieVM.Core.Compile.Injection.Extensions;
using CyutieVM.Core.Front.Rewriting;

namespace CyutieVM.Core.Front.Cil;

/// <summary>Copies into the module every called framework member whose code the module can contain.</summary>
internal sealed class HostCallCopyRewrite : IInputRewrite
{
    private const string HolderName = "HostCalls";

    public bool IsEnabled(RewriteContext context)
    {
        return context.Options.CopyLimit > 0;
    }

    public void Apply(RewriteContext context)
    {
        var module = context.Module;
        var most = context.Options.CopyLimit;
        var kept = context.Options.NativeMethods;

        // This includes types whose bodies stay native. The engine refuses an entry from inside the module and native
        // code that called a copy would make one. A call to such a type is not a host call either.
        HashSet<TypeDefinition> own = [.. Program(module)];
        var bodies = own.SelectMany(type => type.Methods)
            .Where(method => method.CilMethodBody is not null && !kept.Contains(method))
            .ToList();
        var crossed = Crossed(bodies, own);
        var taking = ChooseMethods(Reached(crossed), crossed, most);
        if (taking.Count == 0) return;

        Dictionary<MethodDefinition, MethodDefinition> copied = new(ReferenceEqualityComparer.Instance);
        Copy(module, Holder(module), taking, copied);
        Retarget(bodies, copied);
    }

    private static IEnumerable<TypeDefinition> Program(ModuleDefinition module)
    {
        return module.TopLevelTypes.SelfAndNested()
            .Where(type => !ToolchainTypes.IsToolchainOwn(type) && !RuntimeSource.IsCloned(type));
    }

    private static HashSet<MethodDefinition> Crossed(
        IEnumerable<MethodDefinition> bodies, HashSet<TypeDefinition> own)
    {
        HashSet<MethodDefinition> crossed = new(ReferenceEqualityComparer.Instance);
        foreach (var method in bodies)
            foreach (var called in Calls(method))
                if (called.DeclaringType is { } declaring && !own.Contains(declaring))
                    crossed.Add(called);

        return crossed;
    }

    private static List<MethodDefinition> ChooseMethods(
        Dictionary<MethodDefinition, List<MethodDefinition>> calls,
        HashSet<MethodDefinition> crossed,
        int most)
    {
        HashSet<MethodDefinition> chosen = new(ReferenceEqualityComparer.Instance);
        HashSet<MethodDefinition> boundary = new(crossed, ReferenceEqualityComparer.Instance);
        while (chosen.Count < most)
        {
            HashSet<MethodDefinition>? best = null;
            var bestBy = 1;
            foreach (var candidate in calls.Keys)
            {
                if (chosen.Contains(candidate)) continue;

                var taking = Taking(candidate, chosen, calls);
                if (taking is null || chosen.Count + taking.Count > most) continue;

                var by = Costing(taking, chosen, boundary, calls);
                if (by >= bestBy) continue;

                best = taking;
                bestBy = by;
                if (by < 0) break;
            }

            if (best is null) break;

            foreach (var method in best)
            {
                chosen.Add(method);
                boundary.Remove(method);
            }

            foreach (var called in best.SelectMany(method => calls[method]))
                if (!chosen.Contains(called))
                    boundary.Add(called);
        }

        return [.. chosen];
    }

    private static int Costing(
        HashSet<MethodDefinition> taking,
        HashSet<MethodDefinition> chosen,
        HashSet<MethodDefinition> boundary,
        Dictionary<MethodDefinition, List<MethodDefinition>> calls)
    {
        var leaves = taking.Count(boundary.Contains);
        HashSet<MethodDefinition> arrives = new(ReferenceEqualityComparer.Instance);
        foreach (var called in taking.SelectMany(method => calls[method]))
            if (!boundary.Contains(called) && !chosen.Contains(called) && !taking.Contains(called))
                arrives.Add(called);

        return arrives.Count - leaves;
    }

    private static HashSet<MethodDefinition>? Taking(
        MethodDefinition candidate,
        HashSet<MethodDefinition> chosen,
        Dictionary<MethodDefinition, List<MethodDefinition>> calls)
    {
        HashSet<MethodDefinition> taking = new(ReferenceEqualityComparer.Instance) { candidate };
        Queue<MethodDefinition> walking = new([candidate]);
        while (walking.Count > 0)
            foreach (var called in calls[walking.Dequeue()])
            {
                if (taking.Contains(called) || chosen.Contains(called) || Visible(called)) continue;
                if (!calls.ContainsKey(called)) return null;

                taking.Add(called);
                walking.Enqueue(called);
            }

        return taking;
    }

    private static Dictionary<MethodDefinition, List<MethodDefinition>> Reached(HashSet<MethodDefinition> crossed)
    {
        Dictionary<MethodDefinition, List<MethodDefinition>> calls = new(ReferenceEqualityComparer.Instance);
        Queue<MethodDefinition> walking = new(crossed);
        HashSet<MethodDefinition> seen = new(crossed, ReferenceEqualityComparer.Instance);
        while (walking.Count > 0)
        {
            var method = walking.Dequeue();
            if (!IsAbsorbable(method)) continue;

            var called = Calls(method).ToList();
            calls[method] = called;
            foreach (var one in called)
                if (seen.Add(one))
                    walking.Enqueue(one);
        }

        return calls;
    }

    private static IEnumerable<MethodDefinition> Calls(MethodDefinition method)
    {
        if (method.CilMethodBody is not { } body) yield break;

        foreach (var instruction in body.Instructions)
            if (Called(instruction.Operand) is { } called && Resolved(called) is { } definition)
                yield return definition;
    }

    private static TypeDefinition Holder(ModuleDefinition module)
    {
        var held = module.TopLevelTypes.FirstOrDefault(one => one.Name == HolderName);
        if (held is not null) return held;

        var made = new TypeDefinition(
            null,
            HolderName,
            TypeAttributes.NotPublic | TypeAttributes.Abstract | TypeAttributes.Sealed,
            module.CorLibTypeFactory.Object.Type);

        module.TopLevelTypes.Add(made);

        return made;
    }

    private static bool IsAbsorbable(MethodDefinition method)
    {
        if (!method.IsStatic || method.IsInternalCall || method.IsNative || method.IsAbstract) return false;
        if (method.GenericParameters.Count > 0 || method.DeclaringType?.GenericParameters.Count > 0) return false;
        if (method.CilMethodBody is not { } body) return false;
        if (method.Signature is not { } signature) return false;

        // A copy the front end cannot read would ship the framework's body as CLR code.
        if (!LiftableBody.Reads(method)) return false;

        // A runtime may replace a member that has an attribute this module cannot name. A copy of Interlocked's
        // increment would lose atomicity.
        if (method.CustomAttributes.Any(Unbound)) return false;

        // The dispersal, variant and handler-before-try passes expect to have created every exception region they read.
        if (body.ExceptionHandlers.Count > 0) return false;
        if (!Visible(signature.ReturnType) || !signature.ParameterTypes.All(Visible)) return false;
        if (!body.LocalVariables.All(local => Visible(local.VariableType))) return false;

        // A foreign struct cannot be stored or type tested because it has no type key. Primitives are fine.
        if (!IsStorable(signature.ReturnType) || !signature.ParameterTypes.All(IsStorable)) return false;
        if (!body.LocalVariables.All(local => IsStorable(local.VariableType))) return false;

        foreach (var instruction in body.Instructions)
        {
            // Callee accessibility is checked later. A callee this module cannot name is copied too and this body is
            // dropped if that fails.
            if (Called(instruction.Operand) is { } called && Resolved(called) is null) return false;

            if (FieldOperand(instruction.Operand) is { } field)
            {
                if (Resolved(field) is not { } held || !Visible(held)) return false;

                // A framework static has no cell in the static layout. An instance field needs none because it is read
                // from a value.
                if (held.IsStatic) return false;
            }
            if (instruction.Operand is ITypeDefOrRef named && !Reaches(named)) return false;
        }

        return true;
    }

    private static void Copy(
        ModuleDefinition module,
        TypeDefinition holder,
        List<MethodDefinition> taking,
        Dictionary<MethodDefinition, MethodDefinition> copied)
    {
        var cloner = new MemberCloner(module);
        foreach (var method in taking) cloner.Include(method);

        var result = cloner.Clone();
        foreach (var method in taking)
        {
            if (result.GetClonedMember(method) is not { } clone) continue;

            // Only the accessibility changes.
            clone.Attributes = (clone.Attributes & ~MethodAttributes.MemberAccessMask) | MethodAttributes.Assembly;

            if (!method.IsStatic) Receive(module, method, clone);

            holder.Methods.Add(clone);
            copied[method] = clone;
        }
    }

    private static void Receive(ModuleDefinition module, MethodDefinition method, MethodDefinition clone)
    {
        if (clone.Signature is not { } signature || method.DeclaringType is not { } receiver) return;

        signature.HasThis = false;
        signature.ParameterTypes.Insert(
            0, module.DefaultImporter.ImportTypeSignature(receiver.ToTypeSignature(false)));
        clone.Attributes |= MethodAttributes.Static;
        clone.Parameters.PullUpdatesFromMethodSignature();
    }

    private static void Retarget(
        IEnumerable<MethodDefinition> bodies, Dictionary<MethodDefinition, MethodDefinition> copied)
    {
        foreach (var method in bodies)
        {
            if (method.CilMethodBody is not { } body) continue;

            foreach (var instruction in body.Instructions)
            {
                if (Called(instruction.Operand) is not { } called) continue;
                if (Resolved(called) is not { } definition) continue;
                if (!copied.TryGetValue(definition, out var clone)) continue;
                if (ReferenceEquals(instruction.Operand, clone)) continue;

                // A copy is static and a callvirt to it becomes a call. The pushed receiver is its first argument.
                if (instruction.OpCode.Code == CilCode.Callvirt) instruction.OpCode = CilOpCodes.Call;

                instruction.Operand = clone;
            }
        }
    }

    private static bool Unbound(CustomAttribute attribute)
    {
        return !Reaches(attribute.Constructor?.DeclaringType);
    }

    private static IMethodDescriptor? Called(object? operand)
    {
        return operand is IMethodDescriptor called && operand is not MemberReference { IsField: true }
            ? called
            : null;
    }

    private static IFieldDescriptor? FieldOperand(object? operand)
    {
        return operand is IFieldDescriptor field && operand is not MemberReference { IsField: false } ? field : null;
    }

    private static MethodDefinition? Resolved(IMethodDescriptor called)
    {
        return called.ContextModule?.RuntimeContext is { } context && called.TryResolve(context, out var definition)
            ? definition
            : null;
    }

    private static FieldDefinition? Resolved(IFieldDescriptor field)
    {
        return field.ContextModule?.RuntimeContext is { } context && field.TryResolve(context, out var definition)
            ? definition
            : null;
    }

    private static bool Reaches(ITypeDescriptor? type)
    {
        return type?.ContextModule?.RuntimeContext is { } context
               && type.TryResolve(context, out var definition)
               && Visible(definition);
    }

    private static bool Visible(IMemberDefinition? member)
    {
        return member switch
        {
            MethodDefinition method => method.IsPublic && Visible(method.DeclaringType),
            FieldDefinition field => field.IsPublic && Visible(field.DeclaringType),
            TypeDefinition type => Visible(type),
            _ => false
        };
    }

    private static bool IsStorable(TypeSignature? type)
    {
        return type switch
        {
            null => false,
            CorLibTypeSignature => true,
            GenericInstanceTypeSignature instance => !instance.IsValueType && instance.TypeArguments.All(IsStorable),
            SzArrayTypeSignature array => IsStorable(array.BaseType),
            ByReferenceTypeSignature held => IsStorable(held.BaseType),
            _ => !type.IsValueType
        };
    }

    private static bool Visible(TypeDefinition? type)
    {
        for (var at = type; at is not null; at = at.DeclaringType)
            if (!at.IsPublic)
                return false;

        return type is not null;
    }

    private static bool Visible(TypeSignature? signature)
    {
        switch (signature)
        {
            case null:
                return false;
            case CorLibTypeSignature:
                return true;
            case GenericInstanceTypeSignature instance:
                return Reaches(instance.GenericType) && instance.TypeArguments.All(Visible);
            case GenericParameterSignature:
                return false;
            case TypeSpecificationSignature nested:
                return Visible(nested.BaseType);
            case SentinelTypeSignature or FunctionPointerTypeSignature:
                return false;
            default:
                return Reaches(signature);
        }
    }
}
