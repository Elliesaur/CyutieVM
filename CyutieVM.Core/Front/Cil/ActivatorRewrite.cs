using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Cil.Extensions;
using CyutieVM.Core.Front.Cil.Patterns;
using CyutieVM.Core.Front.Metadata;
using CyutieVM.Core.Front.Reflection;
using CyutieVM.Core.Front.Rewriting;

namespace CyutieVM.Core.Front.Cil;

/// <summary>Rewrites each activation of one of the program's own classes into a construction of it.</summary>
internal sealed class ActivatorRewrite : IInputRewrite
{
    /// <summary>Rewrites the activations of one module.</summary>
    /// <exception cref="NotSupportedException">Occurs when an activation names its type by a computed name.</exception>
    public void Apply(RewriteContext context)
    {
        var module = context.Module;

        foreach (var type in module.GetAllTypes())
        foreach (var method in type.Methods)
            if (method.CilMethodBody is { } body && body.Instructions.Any(IsActivation))
                Rewrite(module, method, body);
    }

    private static void Rewrite(ModuleDefinition module, MethodDefinition method, CilMethodBody body)
    {
        foreach (var call in body.Instructions.Where(IsActivation).ToList())
        {
            // Lift the body again after each rewrite.
            var view = LiftedBody.Of(body);
            var stack = view.Stack;
            var callee = (IMethodDescriptor)call.Operand!;
            var made = callee.Signature!.ParameterTypes switch
            {
                [] => Generic(callee),
                [_] or [_, _] when callee.Signature.ParameterTypes[0].IsTypeOf("System", "Type") => Typed(view, call),
                [_, _] => Named(module, method, body, stack, call),
                _ => null
            };

            if (made is not { } activated) continue;

            // Every form except the generic one returns an object. A struct is boxed for it.
            var construction = Construction(body, activated.Type, activated.NonPublic,
                callee.Signature.ParameterTypes.Count);
            call.ReplaceWith(construction[0].OpCode, construction[0].Operand);
            body.Instructions.InsertRange(body.Instructions.IndexOf(call) + 1, construction[1..]);
        }
    }

    // Activator.CreateInstance<T>() over an own type.
    private static (TypeDefinition Type, bool NonPublic)? Generic(IMethodDescriptor callee)
    {
        return callee is MethodSpecification { Signature.TypeArguments: [var made] }
               && OwnDefinitions.FindType(made) is { } type
               && Constructs(type, false)
            ? (type, false)
            : null;
    }

    // Activator.CreateInstance(typeof(T)) over an own type with an optional constant nonPublic.
    private static (TypeDefinition Type, bool NonPublic)? Typed(LiftedBody view, CilInstruction call)
    {
        var arity = ((IMethodDescriptor)call.Operand!).Signature!.ParameterTypes.Count;
        var nonPublic = arity == 2 ? view.Stack.Find(call, 0) : null;
        if (ReflectionSiteLowering.OwnTypeof(view, call, arity - 1) is not var (type, making)
            || (nonPublic is not null && nonPublic.IsLdcI4() != true))
            return null;

        var hidden = nonPublic?.GetLdcI4Constant() is { } flag && flag != 0;
        if (!Constructs(type, hidden)) return null;

        foreach (var produced in making.Append(nonPublic).OfType<CilInstruction>())
            produced.ReplaceWithNop();

        return (type, hidden);
    }

    // Activator.CreateInstance(assemblyName, typeName).Unwrap() over an own type of this assembly.
    private static (TypeDefinition Type, bool NonPublic)? Named(
        ModuleDefinition module, MethodDefinition method, CilMethodBody body, StackProducers stack, CilInstruction call)
    {
        var assembly = stack.Find(call, 1);
        var named = stack.Find(call, 0);

        // A null assembly name is the executing assembly's.
        if (assembly is { OpCode.Code: CilCode.Ldstr, Operand: string other }
            && !string.Equals(other.Split(',')[0].Trim(), module.Assembly?.Name, StringComparison.OrdinalIgnoreCase))
            return null;

        if (assembly?.OpCode.Code is not (CilCode.Ldstr or CilCode.Ldnull)
            || named is not { OpCode.Code: CilCode.Ldstr, Operand: string name })
            throw new NotSupportedException(
                $"'{method.FullName}' activates a type by a name it computes but the program's own types ship under "
                + "drawn names.");

        if (module.GetAllTypes().FirstOrDefault(type => type.FullName == name) is not { } found
            || !Constructs(found, false))
            return null;

        var unwrap = body.Instructions.FirstOrDefault(instruction =>
            instruction is { Operand: IMethodDescriptor { Name.Value: "Unwrap" } }
            && ReferenceEquals(stack.Find(instruction, 0), call));
        if (unwrap is null)
            throw new NotSupportedException(
                $"'{method.FullName}' keeps the handle of an activated '{name}' and the host cannot hold it.");

        assembly.ReplaceWithNop();
        named.ReplaceWithNop();
        unwrap.ReplaceWithNop();

        return (found, false);
    }

    // A class needs a constructor it may call. A struct without one is its default value.
    private static bool Constructs(TypeDefinition type, bool nonPublic)
    {
        return type is { IsAbstract: false, IsInterface: false, GenericParameters.Count: 0 }
               && (type.IsValueType || Constructor(type, nonPublic) is not null);
    }

    private static CilInstruction[] Construction(CilMethodBody body, TypeDefinition type, bool nonPublic, int arity)
    {
        var constructor = Constructor(type, nonPublic);
        if (!type.IsValueType) return [new CilInstruction(CilOpCodes.Newobj, constructor!)];

        var made = body.Declare(new CilLocalVariable(type.ToTypeSignature(true)));
        CilInstruction[] construction =
        [
            new(CilOpCodes.Ldloca, made),
            constructor is null ? new(CilOpCodes.Initobj, type) : new(CilOpCodes.Call, constructor),
            new(CilOpCodes.Ldloc, made)
        ];

        return arity > 0 ? [.. construction, new CilInstruction(CilOpCodes.Box, type)] : construction;
    }

    private static MethodDefinition? Constructor(TypeDefinition type, bool nonPublic)
    {
        return type.Methods.FirstOrDefault(method => method is
        {
            IsConstructor: true, IsStatic: false, Signature.ParameterTypes.Count: 0
        } && (method.IsPublic || nonPublic));
    }

    private static bool IsActivation(CilInstruction instruction)
    {
        return instruction is { OpCode.Code: CilCode.Call, Operand: IMethodDescriptor callee }
               && callee.Name == nameof(Activator.CreateInstance)
               && callee.DeclaringType?.IsTypeOf("System", "Activator") == true
               && callee.Signature?.ParameterTypes is [] or [_] or [_, _]
               && (callee.Signature.ParameterTypes.Count < 2
                   || callee.Signature.ParameterTypes[1].IsTypeOf("System", "Boolean")
                   || callee.Signature.ParameterTypes.All(text => text.IsTypeOf("System", "String")));
    }
}
