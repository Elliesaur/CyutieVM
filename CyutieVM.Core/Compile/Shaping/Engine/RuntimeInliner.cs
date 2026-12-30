using System.Globalization;
using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Compile.Injection.Extensions;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Front.Cil.Extensions;

namespace CyutieVM.Core.Compile.Shaping.Engine;

internal sealed class RuntimeInliner : IProtectionStage
{
    private const int BodyBudget = 64;

    private const int Rounds = 5;

    public string Name => "inliner";

    public IReadOnlyList<TypeDefinition> Run(IReadOnlyList<TypeDefinition> injected, RuntimeShaping shaping)
    {
        Inline(injected, shaping.Roots);
        return injected;
    }

    /// <summary>Inlines every small injected method into its callers and then drops what is unreached.</summary>
    public static int Inline(IReadOnlyList<TypeDefinition> injected, IReadOnlyList<MethodDefinition> roots)
    {
        var all = injected.SelfAndNested().ToList();
        var kept = new HashSet<MethodDefinition>(roots, ReferenceEqualityComparer.Instance);
        var spliced = SpliceAll(all, false, new HashSet<MethodDefinition>());

        Drop(all, kept);
        return spliced;
    }

    /// <summary>
    ///     Inlines every small method that calls no other method of the set into its callers. Nothing is deleted.
    /// </summary>
    public static int InlineLeaves(IReadOnlyList<TypeDefinition> declared, IReadOnlySet<MethodDefinition> kept)
    {
        return SpliceAll(declared.SelfAndNested().ToList(), true, kept);
    }

    private static int SpliceAll(List<TypeDefinition> all, bool leavesOnly, IReadOnlySet<MethodDefinition> kept)
    {
        var spliced = 0;

        // Each body's length before any round. The inlining budget judges helpers by it to make the result independent
        // of which callee was absorbed first.
        var arrived = new Dictionary<MethodDefinition, int>(ReferenceEqualityComparer.Instance);
        foreach (var type in all)
        foreach (var method in type.Methods)
            if (method.CilMethodBody is { } body)
                arrived[method] = body.Instructions.Count;

        for (var round = 0; round < Rounds; round++)
        {
            var taken = AddressTaken(all);
            var leaves = leavesOnly ? Leaves(all, taken, arrived, kept) : null;
            var before = spliced;
            foreach (var type in all)
            foreach (var caller in type.Methods)
                if (caller.CilMethodBody is { } body)
                    spliced += InlineInto(caller, body, taken, arrived, leaves);

            if (spliced == before) break;
        }

        return spliced;
    }

    private static IReadOnlySet<MethodDefinition> Leaves(
        List<TypeDefinition> all, IReadOnlySet<MethodDefinition> taken,
        IReadOnlyDictionary<MethodDefinition, int> arrived, IReadOnlySet<MethodDefinition> kept)
    {
        var within = new HashSet<MethodDefinition>(ReferenceEqualityComparer.Instance);
        foreach (var type in all)
        foreach (var method in type.Methods)
            within.Add(method);

        var leaves = new HashSet<MethodDefinition>(ReferenceEqualityComparer.Instance);
        foreach (var method in within)
        {
            if (taken.Contains(method) || kept.Contains(method) || !IsSplicable(method, method, arrived)) continue;

            var calls = false;
            foreach (var instruction in method.CilMethodBody!.Instructions)
                if (instruction.Operand is MethodDefinition called && within.Contains(called))
                {
                    calls = true;
                    break;
                }

            if (!calls) leaves.Add(method);
        }

        return leaves;
    }

    private static int InlineInto(
        MethodDefinition caller, CilMethodBody body, IReadOnlySet<MethodDefinition> taken,
        IReadOnlyDictionary<MethodDefinition, int> arrived, IReadOnlySet<MethodDefinition>? leaves)
    {
        var spliced = 0;

        // Read once and only where a call may be spliced. Inlining keeps the stack effect of the call and writes only
        // after it. The heights at earlier call sites stay valid.
        StackHeights? heights = null;
        for (var i = body.Instructions.Count - 1; i >= 0; i--)
        {
            // Callvirt counts too because C# calls every instance method that way. IsSplicable refuses virtual and
            // abstract callees. The copy's receivers cannot fail the null check.
            if (body.Instructions[i].OpCode.Code is not (CilCode.Call or CilCode.Callvirt)) continue;
            if (body.Instructions[i].Operand is not MethodDefinition callee) continue;
            if (ReferenceEquals(callee, caller) || taken.Contains(callee)) continue;
            if (leaves is not null && !leaves.Contains(callee)) continue;
            if (!IsSplicable(callee, caller, arrived)) continue;
            if (body.Instructions.Count + callee.CilMethodBody!.Instructions.Count > 1024) continue;
            heights ??= StackHeights.Of(body);
            if (!FitsStackHeight(heights, i, callee)) continue;

            Splice(body, i, callee);
            spliced++;
        }

        if (spliced > 0)
        {
            body.SizeBranches();
            body.ComputeMaxStackOnBuild = true;
        }

        return spliced;
    }

    private static bool FitsStackHeight(
        StackHeights heights, int call, MethodDefinition callee)
    {
        if (!Behind(callee.CilMethodBody!)) return true;
        if (heights.At(call) is not { } holding) return false;

        var arguments = callee.Signature!.ParameterTypes.Count + (callee.IsStatic ? 0 : 1);

        return holding == arguments;
    }

    private static bool Behind(CilMethodBody body)
    {
        var il = body.Instructions;
        il.CalculateOffsets();

        HashSet<int> ahead = [];
        foreach (var instruction in il)
        foreach (var target in CilFlow.Targets(instruction))
            if (target > instruction.Offset)
                ahead.Add(target);

        for (var i = 1; i < il.Count; i++)
        {
            if (CilFlow.FallsThrough(il[i - 1])) continue;

            if (!ahead.Contains(il[i].Offset)) return true;
        }

        return false;
    }

    internal static bool WouldSplice(MethodDefinition callee)
    {
        return IsSplicable(callee, callee, null);
    }

    private static bool IsSplicable(
        MethodDefinition callee, MethodDefinition caller,
        IReadOnlyDictionary<MethodDefinition, int>? arrived)
    {
        if (callee.CilMethodBody is not { } body) return false;

        if ((callee.ImplAttributes & MethodImplAttributes.NoInlining) != 0) return false;

        if (callee.IsVirtual || callee.IsAbstract || callee.IsConstructor) return false;
        if (callee.GenericParameters.Count > 0) return false;
        if (callee.Signature?.GenericParameterCount > 0) return false;

        // An inlined call would skip the callee's type initializer. That is harmless within one type or for instance
        // methods because the initializer has already run.
        if (callee.IsStatic
            && callee.DeclaringType?.GetStaticConstructor() is not null
            && !ReferenceEquals(callee.DeclaringType, caller.DeclaringType))
            return false;
        if (body.ExceptionHandlers.Count > 0) return false;

        var instructions = body.Instructions;
        // Counted on the body as it was written. This bounds how much one splice duplicates. The cap in InlineInto
        // bounds that against the caller's real length.
        var written = arrived is not null && arrived.TryGetValue(callee, out var had)
            ? had
            : instructions.Count;
        if (instructions.Count == 0 || written > BodyBudget) return false;
        if (instructions[^1].OpCode.Code != CilCode.Ret) return false;

        var named = callee.Signature!.ParameterTypes.Count + (callee.IsStatic ? 0 : 1);
        for (var i = 0; i < instructions.Count - 1; i++)
        {
            // An argument index beyond the signature would end up reading an argument of the caller.
            if (ArgumentIndex(instructions[i]) is { } argument && argument >= named) return false;

            // A jmp transfers the frame and leaves no value to land with.
            if (instructions[i].OpCode.Code is CilCode.Jmp) return false;
            if (ReferenceEquals(instructions[i].Operand, callee)) return false;
            // A branch is remapped onto the clones. One that leaves the body has nowhere to land.
            if (instructions[i].OpCode.Code is CilCode.Leave or CilCode.Leave_S
                or CilCode.Endfinally or CilCode.Endfilter)
                return false;
        }

        return true;
    }

    private static void Splice(CilMethodBody body, int index, MethodDefinition callee)
    {
        var arguments = ArgumentLocals(body, callee);
        var locals = new CilLocalVariable[callee.CilMethodBody!.LocalVariables.Count];
        for (var i = 0; i < locals.Length; i++)
        {
            locals[i] = body.Declare(
                new CilLocalVariable(callee.CilMethodBody.LocalVariables[i].VariableType));
        }

        List<CilInstruction> written = [];
        for (var i = arguments.Length - 1; i >= 0; i--)
            written.Add(new CilInstruction(CilOpCodes.Stloc, arguments[i]));

        var cloned = Clone(callee.CilMethodBody, arguments, locals);
        foreach (var instruction in cloned)
            Open(instruction.Operand);
        written.AddRange(cloned);

        body.Instructions[index].OpCode = CilOpCodes.Nop;
        body.Instructions[index].Operand = null;
        body.Instructions.InsertRange(index + 1, written);
    }

    private static bool Implements(TypeDefinition type, MethodDefinition method)
    {
        foreach (var implementation in type.MethodImplementations)
            if (ReferenceEquals(implementation.Body, method))
                return true;

        return false;
    }

    private static void Open(object? operand)
    {
        switch (operand)
        {
            case MethodDefinition method:
                if (method.IsPrivate || method.IsFamily || method.IsFamilyAndAssembly)
                    method.Attributes = (method.Attributes & ~MethodAttributes.MemberAccessMask)
                                        | MethodAttributes.Assembly;
                Open(method.DeclaringType);
                break;
            case FieldDefinition field:
                if (field.IsPrivate || field.IsFamily || field.IsFamilyAndAssembly)
                    field.Attributes = (field.Attributes & ~FieldAttributes.FieldAccessMask)
                                       | FieldAttributes.Assembly;
                Open(field.DeclaringType);
                break;
            case TypeDefinition type:
                if (type.IsNested && !type.IsNestedPublic && !type.IsNestedFamilyOrAssembly)
                    type.Attributes = (type.Attributes & ~TypeAttributes.VisibilityMask)
                                      | TypeAttributes.NestedAssembly;
                break;
            case MemberReference { DeclaringType: TypeDefinition declaring }:
                Open(declaring);
                break;
            case MethodSpecification { Method: MethodDefinition specialized }:
                Open(specialized);
                break;
        }
    }

    private static CilLocalVariable[] ArgumentLocals(CilMethodBody body, MethodDefinition callee)
    {
        List<CilLocalVariable> arguments = [];
        if (!callee.IsStatic && callee.DeclaringType is { } declaring)
        {
            // The receiver of a value type is a managed pointer to it. A local typed as the struct would store a
            // pointer into a slot the size of the value.
            var receiver = declaring.ToTypeSignature(declaring.IsValueType);
            arguments.Add(new CilLocalVariable(
                declaring.IsValueType ? receiver.MakeByReferenceType() : receiver));
        }

        foreach (var parameter in callee.Signature!.ParameterTypes)
            arguments.Add(new CilLocalVariable(parameter));

        body.Declare(arguments);

        return [.. arguments];
    }

    private static List<CilInstruction> Clone(
        CilMethodBody source, CilLocalVariable[] arguments, CilLocalVariable[] locals)
    {
        // A body spliced into once has stale offsets. A label resolved by a stale offset refers to the wrong
        // instruction and the branch compiles but goes elsewhere.
        source.Instructions.CalculateOffsets();
        var originals = source.Instructions;
        var clones = new CilInstruction[originals.Count];
        for (var i = 0; i < originals.Count; i++)
            clones[i] = new CilInstruction(originals[i].OpCode, originals[i].Operand);

        for (var i = 0; i < clones.Length; i++)
        {
            var original = originals[i];
            if (ArgumentIndex(original) is { } argument && argument < arguments.Length)
            {
                clones[i].OpCode = original.IsStarg() ? CilOpCodes.Stloc
                    : original.OpCode.Code is CilCode.Ldarga or CilCode.Ldarga_S ? CilOpCodes.Ldloca
                    : CilOpCodes.Ldloc;
                clones[i].Operand = arguments[argument];
                continue;
            }

            if (LocalIndex(original) is { } slot && slot < locals.Length)
            {
                clones[i].OpCode = original.IsStloc() ? CilOpCodes.Stloc
                    : original.OpCode.Code is CilCode.Ldloca or CilCode.Ldloca_S ? CilOpCodes.Ldloca
                    : CilOpCodes.Ldloc;
                clones[i].Operand = locals[slot];
                continue;
            }

            clones[i].Operand = original.Operand switch
            {
                ICilLabel label => new CilInstructionLabel(clones[IndexOf(originals, label)]),
                IList<ICilLabel> table =>
                    table.Select(t => (ICilLabel)new CilInstructionLabel(clones[IndexOf(originals, t)])).ToList(),
                _ => original.Operand
            };
        }

        // The trailing return becomes a nop. Early returns branch to it and control falls through to what followed the
        // call.
        clones[^1].OpCode = CilOpCodes.Nop;
        clones[^1].Operand = null;

        for (var i = 0; i < clones.Length - 1; i++)
            if (clones[i].OpCode.Code == CilCode.Ret)
            {
                clones[i].OpCode = CilOpCodes.Br;
                clones[i].Operand = new CilInstructionLabel(clones[^1]);
            }

        return [.. clones];
    }

    private static int IndexOf(IList<CilInstruction> instructions, ICilLabel label)
    {
        var at = CilFlow.IndexOf(instructions, label);

        return at >= 0 ? at : instructions.Count - 1;
    }

    private static int? ArgumentIndex(CilInstruction instruction)
    {
        if (!instruction.IsLdarg() && !instruction.IsStarg()
                                   && instruction.OpCode.Code is not (CilCode.Ldarga or CilCode.Ldarga_S))
            return null;

        return instruction.Operand is byte or sbyte or short or ushort or int
            ? Convert.ToInt32(instruction.Operand, CultureInfo.InvariantCulture)
            : instruction.GetParameterIndex();
    }

    private static int? LocalIndex(CilInstruction instruction)
    {
        if (!instruction.IsLdloc() && !instruction.IsStloc()
                                   && instruction.OpCode.Code is not (CilCode.Ldloca or CilCode.Ldloca_S))
            return null;

        return instruction.GetLocalVariableIndex();
    }

    private static IReadOnlySet<MethodDefinition> AddressTaken(IReadOnlyList<TypeDefinition> all)
    {
        var taken = new HashSet<MethodDefinition>(ReferenceEqualityComparer.Instance);
        foreach (var type in all)
        foreach (var method in type.Methods)
        {
            if (method.CilMethodBody is not { } body) continue;
            foreach (var instruction in body.Instructions)
                if (instruction.OpCode.Code is CilCode.Ldftn or CilCode.Ldvirtftn or CilCode.Ldtoken
                    && instruction.Operand is MethodDefinition named)
                    taken.Add(named);
        }

        return taken;
    }

    private static void Drop(IReadOnlyList<TypeDefinition> all, IReadOnlySet<MethodDefinition> kept)
    {
        var named = new HashSet<MethodDefinition>(ReferenceEqualityComparer.Instance);
        foreach (var type in all)
        foreach (var method in type.Methods)
        {
            if (method.CilMethodBody is not { } body) continue;
            foreach (var instruction in body.Instructions)
                if (instruction.Operand is MethodDefinition called)
                    named.Add(called);
        }

        foreach (var type in all)
        foreach (var method in type.Methods.ToArray())
            if (!kept.Contains(method) && !named.Contains(method)
                                       && method is
                                           { IsVirtual: false, IsConstructor: false, IsRuntimeSpecialName: false }
                                       && !Implements(type, method))
                type.Methods.Remove(method);
    }
}
