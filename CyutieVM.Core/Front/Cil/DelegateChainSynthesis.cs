using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Front.Generics;
using CyutieVM.Core.Front.Metadata;
using CyutieVM.Core.Front.Metadata.Extensions;
using CyutieVM.Core.Front.Reflection;
using CyutieVM.Core.Front.Rewriting;
using CyutieVM.Core.Front.Structs;

namespace CyutieVM.Core.Front.Cil;

internal sealed class DelegateChainSynthesis : IInputRewrite
{
    public void Apply(RewriteContext context)
    {
        var module = context.Module;
        var constructors = ConstructorsOf(module);
        var sites = Sites(module, constructors);
        if (sites.Count == 0) return;

        var chain = TemplateCloner.Clone(module, [typeof(DelegateChain)])[0];
        PointHashAtDelegate(module, chain);
        var made = new Dictionary<string, ChainMembers>(StringComparer.Ordinal);
        foreach (var (call, cast, operation, delegateType) in sites)
        {
            var name = delegateType.FullName!;
            if (!made.TryGetValue(name, out var members))
            {
                var invoke = PassedDelegates.InvokeOf(delegateType)!;
                var parts = chain.Fields.First(field => field.Name == "_parts");
                members = new ChainMembers(
                    Running(module, chain, parts, invoke, InvokeOf(module, delegateType), made.Count), made.Count);
                made[name] = members;
            }

            call.Operand = operation switch
            {
                "Combine" => members.Combine ??= Combining(
                    chain, delegateType, constructors[name], members.Run, Member(chain, "Join"), members.Ordinal),
                "Remove" => members.Remove ??= Removing(
                    chain, delegateType, constructors[name], members.Run, Member(chain, "Rest"), "Remove", members.Ordinal),
                _ => members.RemoveAll ??= Removing(
                    chain, delegateType, constructors[name], members.Run, Member(chain, "RestAll"), "RemoveAll",
                    members.Ordinal)
            };

            if (cast is null) continue;

            cast.OpCode = CilOpCodes.Nop;
            cast.Operand = null;
        }

        Redirect(module, chain);
    }

    private static void PointHashAtDelegate(ModuleDefinition module, TypeDefinition chain)
    {
        var hash = module.DefaultImporter.ImportMethod(typeof(Delegate).GetMethod(nameof(GetHashCode), Type.EmptyTypes)!);
        foreach (var instruction in Member(chain, "HashOf").CilMethodBody!.Instructions)
            if (instruction is { OpCode.Code: CilCode.Callvirt, Operand: IMethodDescriptor { Name.Value: "GetHashCode" } })
                instruction.Operand = hash;
    }

    /// <summary>Gathers each delegate type's constructor from the places the module creates one.</summary>
    internal static Dictionary<string, IMethodDescriptor> ConstructorsOf(ModuleDefinition module)
    {
        var constructors = new Dictionary<string, IMethodDescriptor>(StringComparer.Ordinal);
        foreach (var type in module.GetAllTypes())
        foreach (var method in type.Methods)
        {
            if (method.CilMethodBody is not { } body) continue;

            foreach (var instruction in body.Instructions)
                if (instruction is { OpCode.Code: CilCode.Newobj, Operand: IMethodDescriptor made }
                    && DelegateShape.IsDelegateConstructor(made)
                    && DelegateShape.ConstructedName(made) is { } name)
                    constructors.TryAdd(name, made);
        }

        return constructors;
    }

    private static List<(CilInstruction Call, CilInstruction? Cast, string Operation, TypeSignature Delegate)> Sites(
        ModuleDefinition module, Dictionary<string, IMethodDescriptor> constructors)
    {
        List<(CilInstruction, CilInstruction?, string, TypeSignature)> sites = [];
        Dictionary<string, bool> usable = new(StringComparer.Ordinal);

        foreach (var type in module.GetAllTypes())
        foreach (var method in type.Methods)
        {
            if (method.CilMethodBody is not { } body) continue;

            var code = body.Instructions;
            for (var at = 0; at < code.Count; at++)
            {
                if (code[at] is not { OpCode.Code: CilCode.Call, Operand: IMethodDescriptor callee }) continue;

                var operation = IsStatic(callee, "Combine") ? "Combine"
                    : IsStatic(callee, "Remove") ? "Remove"
                    : IsStatic(callee, "RemoveAll") ? "RemoveAll"
                    : null;
                if (operation is null) continue;

                CilInstruction? cast = null;
                TypeSignature? delegateType = null;
                if (at + 1 < code.Count && code[at + 1] is { OpCode.Code: CilCode.Castclass, Operand: ITypeDefOrRef target })
                {
                    cast = code[at + 1];
                    delegateType = target.ToTypeSignature(false);
                }
                else if (constructors.Count == 1)
                {
                    delegateType = (constructors.Values.First().DeclaringType as ITypeDefOrRef)?.ToTypeSignature(false);
                }

                if (delegateType is null || !Usable(module, delegateType, constructors, usable)) continue;

                sites.Add((code[at], cast, operation, delegateType));
            }
        }

        return sites;
    }

    private static bool Usable(
        ModuleDefinition module, TypeSignature delegateType, Dictionary<string, IMethodDescriptor> constructors,
        Dictionary<string, bool> usable)
    {
        if (delegateType.FullName is not { } name) return false;
        if (usable.TryGetValue(name, out var known)) return known;

        var result = constructors.ContainsKey(name)
                     && !GenericMentions.In(delegateType)
                     && PassedDelegates.IsDelegate(delegateType)
                     && PassedDelegates.IsConstructedBy(module, delegateType)
                     && PassedDelegates.InvokeOf(delegateType) is { } invoke
                     && (invoke.ReturnType.IsVoid() || Plain(invoke.ReturnType))
                     && invoke.ParameterTypes.All(IsPassed);
        usable[name] = result;

        return result;
    }

    private static bool IsPassed(TypeSignature type)
    {
        if (type is ByReferenceTypeSignature address) return IsPassed(address.BaseType);

        return type.ElementType != ElementType.TypedByRef && (type.IsValueType || Plain(type));
    }

    private static bool Plain(TypeSignature type)
    {
        return type switch
        {
            CorLibTypeSignature corlib => corlib.ElementType != ElementType.TypedByRef,
            SzArrayTypeSignature array => Plain(array.BaseType),
            GenericInstanceTypeSignature generic => !generic.IsValueType,
            TypeDefOrRefSignature named => !named.IsValueType,
            _ => false
        };
    }

    private static bool IsStatic(IMethodDescriptor callee, string name)
    {
        return FrameworkTypes.IsDelegate(callee.DeclaringType)
               && callee.Name?.ToString() == name
               && callee.Signature is { HasThis: false, ParameterTypes.Count: 2 };
    }

    private static IMethodDescriptor InvokeOf(ModuleDefinition module, TypeSignature delegateType)
    {
        if (delegateType is TypeDefOrRefSignature { Type: TypeDefinition declared })
            return declared.Methods.First(method => method.Name == DelegateShape.InvokeName);

        var opened = PassedDelegates.OpenInvokeOf(delegateType)
                     ?? throw new InvalidOperationException($"'{delegateType.FullName}' declares no Invoke method.");

        return new MemberReference(
            module.DefaultImporter.ImportType(delegateType.ToTypeDefOrRef()),
            DelegateShape.InvokeName,
            module.DefaultImporter.ImportMethodSignature(opened));
    }

    private static MethodDefinition Member(TypeDefinition chain, string name)
    {
        return chain.Methods.First(method => method.Name == name);
    }

    private static MethodDefinition Running(
        ModuleDefinition module, TypeDefinition chain, FieldDefinition parts, MethodSignature invoke,
        IMethodDescriptor invoked, int ordinal)
    {
        var run = new MethodDefinition(
            $"Run{ordinal}",
            MethodAttributes.Assembly | MethodAttributes.HideBySig,
            MethodSignature.CreateInstance(invoke.ReturnType, invoke.ParameterTypes));
        chain.Methods.Add(run);
        run.Parameters.PullUpdatesFromMethodSignature();

        var body = new CilMethodBody();
        var il = body.Instructions;
        var index = new CilLocalVariable(module.CorLibTypeFactory.Int32);
        body.LocalVariables.Add(index);

        CilLocalVariable? last = null;
        if (invoke.ReturnType.ElementType != ElementType.Void)
        {
            last = new CilLocalVariable(invoke.ReturnType);
            body.LocalVariables.Add(last);
        }

        var test = new CilInstructionLabel();
        var again = new CilInstructionLabel();

        il.Add(CilOpCodes.Ldc_I4_0);
        il.Add(CilOpCodes.Stloc, index);
        il.Add(CilOpCodes.Br, test);
        again.Instruction = il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Ldfld, parts);
        il.Add(CilOpCodes.Ldloc, index);
        il.Add(CilOpCodes.Ldelem_Ref);
        for (var parameter = 0; parameter < run.Parameters.Count; parameter++)
            il.Add(CilOpCodes.Ldarg, run.Parameters[parameter]);

        il.Add(CilOpCodes.Callvirt, invoked);
        if (last is not null) il.Add(CilOpCodes.Stloc, last);

        il.Add(CilOpCodes.Ldloc, index);
        il.Add(CilOpCodes.Ldc_I4_1);
        il.Add(CilOpCodes.Add);
        il.Add(CilOpCodes.Stloc, index);
        test.Instruction = il.Add(CilOpCodes.Ldloc, index);
        il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Ldfld, parts);
        il.Add(CilOpCodes.Ldlen);
        il.Add(CilOpCodes.Conv_I4);
        il.Add(CilOpCodes.Blt, again);
        if (last is not null) il.Add(CilOpCodes.Ldloc, last);

        il.Add(CilOpCodes.Ret);
        il.OptimizeMacros();
        run.CilMethodBody = body;

        return run;
    }

    private static MethodDefinition Combining(
        TypeDefinition chain, TypeSignature delegateType, IMethodDescriptor constructor, MethodDefinition run,
        MethodDefinition join, int ordinal)
    {
        var combine = new MethodDefinition(
            $"Combine{ordinal}",
            MethodAttributes.Assembly | MethodAttributes.Static | MethodAttributes.HideBySig,
            MethodSignature.CreateStatic(delegateType, [delegateType, delegateType]));
        chain.Methods.Add(combine);
        combine.Parameters.PullUpdatesFromMethodSignature();

        var body = new CilMethodBody();
        var il = body.Instructions;
        var second = new CilInstructionLabel();
        var both = new CilInstructionLabel();

        il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Brtrue, second);
        il.Add(CilOpCodes.Ldarg_1);
        il.Add(CilOpCodes.Ret);
        second.Instruction = il.Add(CilOpCodes.Ldarg_1);
        il.Add(CilOpCodes.Brtrue, both);
        il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Ret);
        both.Instruction = il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Ldarg_1);
        il.Add(CilOpCodes.Call, join);
        il.Add(CilOpCodes.Ldftn, run);
        il.Add(CilOpCodes.Newobj, constructor);
        il.Add(CilOpCodes.Ret);
        il.OptimizeMacros();
        combine.CilMethodBody = body;

        return combine;
    }

    private static MethodDefinition Removing(
        TypeDefinition chain, TypeSignature delegateType, IMethodDescriptor constructor, MethodDefinition run,
        MethodDefinition rest, string name, int ordinal)
    {
        var chainConstructor = Member(chain, ".ctor");
        var remove = new MethodDefinition(
            $"{name}{ordinal}",
            MethodAttributes.Assembly | MethodAttributes.Static | MethodAttributes.HideBySig,
            MethodSignature.CreateStatic(delegateType, [delegateType, delegateType]));
        chain.Methods.Add(remove);
        remove.Parameters.PullUpdatesFromMethodSignature();

        var body = new CilMethodBody();
        var il = body.Instructions;
        var left = new CilLocalVariable(rest.Signature!.ReturnType);
        body.LocalVariables.Add(left);
        var found = new CilInstructionLabel();
        var some = new CilInstructionLabel();
        var many = new CilInstructionLabel();

        il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Ldarg_1);
        il.Add(CilOpCodes.Call, rest);
        il.Add(CilOpCodes.Stloc, left);
        il.Add(CilOpCodes.Ldloc, left);
        il.Add(CilOpCodes.Brtrue, found);
        il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Ret);
        found.Instruction = il.Add(CilOpCodes.Ldloc, left);
        il.Add(CilOpCodes.Ldlen);
        il.Add(CilOpCodes.Conv_I4);
        il.Add(CilOpCodes.Brtrue, some);
        il.Add(CilOpCodes.Ldnull);
        il.Add(CilOpCodes.Ret);
        some.Instruction = il.Add(CilOpCodes.Ldloc, left);
        il.Add(CilOpCodes.Ldlen);
        il.Add(CilOpCodes.Conv_I4);
        il.Add(CilOpCodes.Ldc_I4_1);
        il.Add(CilOpCodes.Bne_Un, many);
        il.Add(CilOpCodes.Ldloc, left);
        il.Add(CilOpCodes.Ldc_I4_0);
        il.Add(CilOpCodes.Ldelem_Ref);
        il.Add(CilOpCodes.Ret);
        many.Instruction = il.Add(CilOpCodes.Ldloc, left);
        il.Add(CilOpCodes.Newobj, chainConstructor);
        il.Add(CilOpCodes.Ldftn, run);
        il.Add(CilOpCodes.Newobj, constructor);
        il.Add(CilOpCodes.Ret);
        il.OptimizeMacros();
        remove.CilMethodBody = body;

        return remove;
    }

    private static void Redirect(ModuleDefinition module, TypeDefinition chain)
    {
        var same = Member(chain, "Same");
        var hash = Member(chain, "HashOf");
        var listed = Member(chain, "Listed");
        Dictionary<string, bool> casts = new(StringComparer.Ordinal);

        foreach (var type in module.GetAllTypes().ToArray())
        {
            if (ReferenceEquals(type, chain)) continue;

            foreach (var method in type.Methods)
            {
                if (method.CilMethodBody is not { } body) continue;

                var code = body.Instructions;
                var changed = false;
                for (var at = code.Count - 1; at >= 0; at--)
                {
                    var instruction = code[at];
                    if (instruction is { OpCode.Code: CilCode.Castclass, Operand: ITypeDefOrRef target })
                    {
                        if (at > 0 && code[at - 1].OpCode.Code == CilCode.Ldelem_Ref && CastsDelegate(module, target, casts))
                        {
                            instruction.OpCode = CilOpCodes.Nop;
                            instruction.Operand = null;
                            changed = true;
                        }

                        continue;
                    }

                    if (instruction is not { OpCode.Code: CilCode.Call or CilCode.Callvirt, Operand: IMethodDescriptor callee }) continue;
                    if (!FrameworkTypes.IsDelegateBase(callee.DeclaringType)) continue;
                    if (callee.Signature is not { } signature) continue;

                    switch (callee.Name?.ToString())
                    {
                        case "op_Equality" when signature is { HasThis: false, ParameterTypes.Count: 2 } && !AfterNull(code, at):
                            instruction.OpCode = CilOpCodes.Call;
                            instruction.Operand = same;
                            changed = true;
                            break;
                        case "op_Inequality" when signature is { HasThis: false, ParameterTypes.Count: 2 } && !AfterNull(code, at):
                            instruction.OpCode = CilOpCodes.Call;
                            instruction.Operand = same;
                            code.Insert(at + 1, new CilInstruction(CilOpCodes.Ldc_I4_0));
                            code.Insert(at + 2, new CilInstruction(CilOpCodes.Ceq));
                            changed = true;
                            break;
                        case "GetHashCode" when signature is { HasThis: true, ParameterTypes.Count: 0 }:
                            instruction.OpCode = CilOpCodes.Call;
                            instruction.Operand = hash;
                            changed = true;
                            break;
                        case "GetInvocationList" when signature is { HasThis: true, ParameterTypes.Count: 0 }:
                            instruction.OpCode = CilOpCodes.Call;
                            instruction.Operand = listed;
                            changed = true;
                            break;
                    }
                }

                if (changed) code.CalculateOffsets();
            }
        }
    }

    private static bool AfterNull(CilInstructionCollection code, int at)
    {
        return at > 0 && code[at - 1].OpCode.Code == CilCode.Ldnull;
    }

    private static bool CastsDelegate(ModuleDefinition module, ITypeDefOrRef target, Dictionary<string, bool> casts)
    {
        var delegateType = target.ToTypeSignature(false);
        if (delegateType.FullName is not { } name) return false;
        if (casts.TryGetValue(name, out var known)) return known;

        var result = !GenericMentions.In(delegateType)
                     && PassedDelegates.IsDelegate(delegateType)
                     && PassedDelegates.IsConstructedBy(module, delegateType);
        casts[name] = result;

        return result;
    }

    private sealed class ChainMembers
    {
        public ChainMembers(MethodDefinition run, int ordinal)
        {
            Run = run;
            Ordinal = ordinal;
        }

        public MethodDefinition Run { get; }

        public int Ordinal { get; }

        public MethodDefinition? Combine { get; set; }

        public MethodDefinition? Remove { get; set; }

        public MethodDefinition? RemoveAll { get; set; }
    }
}
