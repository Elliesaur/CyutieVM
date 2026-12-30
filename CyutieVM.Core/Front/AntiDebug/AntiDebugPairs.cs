using System.Buffers.Binary;
using AsmResolver.DotNet;
using AsmResolver.DotNet.Cloning;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Collections;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Compile.Shaping.Engine;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Compile.Injection.Extensions;

namespace CyutieVM.Core.Front.AntiDebug;

/// <summary>Gives chosen engine routines and every anti-debug service a second copy of the same IL.</summary>
internal static class AntiDebugPairs
{
    private const int Smallest = 24;

    public static void Fill(
        ModuleDefinition module, AntiDebugPlacement placed, IReadOnlyCollection<TypeDefinition> engine, AntiDebugLevel level,
        KeySchedule keys, bool traceable, InjectedNameStyle style)
    {
        var entry = FindService(placed.Services, ElementType.I8, ElementType.I4);
        var pairs = FindService(placed.Services, ElementType.I4, null);
        var handle = placed.Services.Single(IsHandle);

        var draw = new Random(BinaryPrimitives.ReadInt32LittleEndian(keys.Subkey("anti-debug/pairs/v1", 4)));
        var candidates = engine
            .SelfAndNested()
            .SelectMany(type => type.Methods)
            .Where(method => !placed.Owns(method) && IsEligible(method, module))
            .OrderBy(method => method.MetadataToken.ToUInt32())
            .ThenBy(method => method.FullName, StringComparer.Ordinal)
            .ToList();

        Dictionary<MethodDefinition, int> reaches = new(ReferenceEqualityComparer.Instance);
        foreach (var type in module.TopLevelTypes.SelfAndNested())
        foreach (var method in type.Methods)
        {
            if (method.CilMethodBody is not { } body) continue;

            foreach (var instruction in body.Instructions)
                if (instruction.Operand is MethodDefinition called)
                    reaches[called] = reaches.TryGetValue(called, out var held) ? held + 1 : 1;
        }

        List<MethodDefinition> originals = [];
        var wanted = AntiDebugInjection.Count(level, 4, 8, 16);

        // Half the set comes from the most called routines and half from all candidates to vary between builds.
        var reached = candidates
            .OrderByDescending(method => reaches.GetValueOrDefault(method))
            .ThenBy(method => method.FullName, StringComparer.Ordinal)
            .Take(wanted > candidates.Count / 8 ? wanted : candidates.Count / 8)
            .ToList();

        while (originals.Count < wanted / 2 && reached.Count > 0)
        {
            var at = draw.Next(reached.Count);
            originals.Add(reached[at]);
            candidates.Remove(reached[at]);
            reached.RemoveAt(at);
        }

        while (originals.Count < wanted && candidates.Count > 0)
        {
            var at = draw.Next(candidates.Count);
            originals.Add(candidates[at]);
            candidates.RemoveAt(at);
        }

        var services = placed.Services.Where(method => method.IsStatic
                                                       && !method.IsConstructor
                                                       && method.CilMethodBody is not null
                                                       && method.ImplementationMap is null
                                                       && !IsWritten(method)).ToList();
        originals.AddRange(services);

        // The members are written before the bodies are copied to make each copy match what ships. Pairs go in the
        // module type because an engine hook does not reach it.
        var apart = module.GetOrCreateModuleType();
        var names = traceable ? null : RuntimeRenamer.DrawEmittedNames(keys, originals.Count, "anti-debug", style);
        List<MethodDefinition> pairBodies = [];
        for (var at = 0; at < originals.Count; at++)
        {
            var original = originals[at];
            var pair = new MethodDefinition(
                names?[at] ?? $"{original.Name}Pair",
                MethodAttributes.Assembly | MethodAttributes.Static | MethodAttributes.HideBySig,
                original.Signature);
            apart.Methods.Add(pair);
            pairBodies.Add(pair);
        }

        List<MethodDefinition> sides = [];
        for (var at = 0; at < originals.Count; at++)
        {
            sides.Add(originals[at]);
            sides.Add(pairBodies[at]);
        }

        WriteEntry(entry, sides);
        WritePairs(pairs, originals.Count);
        WriteHandle(handle, sides);

        for (var at = 0; at < originals.Count; at++)
        {
            Copy(module, originals[at], pairBodies[at]);
            if (!Matches(originals[at].CilMethodBody!, pairBodies[at].CilMethodBody!))
                throw new InvalidOperationException(
                    $"The pair of {originals[at].FullName} differs from it and comparing the two would find nothing.");

            originals[at].ImplAttributes |= MethodImplAttributes.AggressiveOptimization;
            pairBodies[at].ImplAttributes |= MethodImplAttributes.AggressiveOptimization | MethodImplAttributes.NoInlining;
        }
    }

    /// <summary>Determines whether a service is one whose body this class writes.</summary>
    public static bool IsWritten(MethodDefinition method)
    {
        return MatchesSignature(method, ElementType.I8, ElementType.I4)
               || MatchesSignature(method, ElementType.I4, null)
               || IsHandle(method);
    }

    private static bool IsEligible(MethodDefinition method, ModuleDefinition module)
    {
        if (!method.IsStatic || method.IsConstructor || method.GenericParameters.Count > 0) return false;
        if (method.DeclaringType is not { } declaring || declaring.GenericParameters.Count > 0) return false;
        if (method.CilMethodBody is not { } body || method.ImplementationMap is not null) return false;
        if ((method.ImplAttributes & MethodImplAttributes.AggressiveOptimization) != 0) return false;

        if (!Reachable(method, module)) return false;

        var size = 0;
        foreach (var instruction in body.Instructions)
        {
            size += instruction.Size;
            if (instruction.OpCode.Code == CilCode.Tailcall) return false;
            if (!Reachable(instruction.Operand, module)) return false;
        }

        foreach (var local in body.LocalVariables)
            if (!Reachable(local.VariableType, module))
                return false;

        foreach (var handler in body.ExceptionHandlers)
            if (handler.ExceptionType is not null && !Reachable(handler.ExceptionType, module))
                return false;

        return size >= Smallest && Reachable(method.Signature, module);
    }

    private static bool Reachable(object? operand, ModuleDefinition module)
    {
        return operand switch
        {
            null => true,
            TypeDefinition type => Visible(type, module),
            TypeReference => true,
            TypeSpecification specification => Reachable(specification.Signature, module),
            TypeSignature signature => SignatureReachable(signature, module),
            FieldDefinition field => !field.IsPrivate && !field.IsFamily && Visible(field.DeclaringType, module)
                                     && Reachable(field.Signature?.FieldType, module),
            MethodDefinition defined => !defined.IsPrivate && !defined.IsFamily && Visible(defined.DeclaringType, module)
                                        && Reachable(defined.Signature, module),
            MethodSpecification specification => Reachable(specification.Method, module)
                                                 && (specification.Signature?.TypeArguments.All(argument =>
                                                     SignatureReachable(argument, module)) ?? true),
            MemberReference reference => Reachable(reference.Parent, module),
            MethodSignature signature => SignatureReachable(signature.ReturnType, module)
                                         && signature.ParameterTypes.All(type => SignatureReachable(type, module)),
            StandAloneSignature => false,
            _ => true
        };
    }

    private static bool SignatureReachable(TypeSignature? signature, ModuleDefinition module)
    {
        return signature switch
        {
            null => true,
            TypeDefOrRefSignature named => named.Type is not TypeDefinition defined || Visible(defined, module),
            GenericInstanceTypeSignature generic => (generic.GenericType is not TypeDefinition defined || Visible(defined, module))
                                                    && generic.TypeArguments.All(argument => SignatureReachable(argument, module)),
            TypeSpecificationSignature wrapped => SignatureReachable(wrapped.BaseType, module),
            _ => true
        };
    }

    private static bool Visible(TypeDefinition? type, ModuleDefinition module)
    {
        for (var at = type; at is not null; at = at.DeclaringType)
        {
            if (!ReferenceEquals(at.DeclaringModule, module)) return true;
            if (at.IsNested && !(at.IsNestedPublic || at.IsNestedAssembly || at.IsNestedFamilyOrAssembly)) return false;
        }

        return true;
    }

    private static MethodDefinition FindService(IEnumerable<MethodDefinition> services, ElementType returns, ElementType? takes)
    {
        return services.Single(method => MatchesSignature(method, returns, takes));
    }

    private static bool MatchesSignature(MethodDefinition method, ElementType returns, ElementType? takes)
    {
        return method is { IsStatic: true, Signature: { } signature }
               && signature.ReturnType.ElementType == returns
               && (takes is { } taken
                   ? signature.ParameterTypes.Count == 1 && signature.ParameterTypes[0].ElementType == taken
                   : signature.ParameterTypes.Count == 0);
    }

    private static bool IsHandle(MethodDefinition method)
    {
        return method.Signature is { ParameterTypes.Count: 1 } signature
               && signature.ReturnType.IsTypeOf("System", "RuntimeMethodHandle");
    }

    private static void WriteEntry(MethodDefinition entry, IReadOnlyList<MethodDefinition> sides)
    {
        var body = new CilMethodBody();
        var instructions = body.Instructions;
        var none = new CilInstruction(CilOpCodes.Ldc_I8, 0L);
        List<CilInstruction> cases = [.. sides.Select(side => new CilInstruction(CilOpCodes.Ldftn, side))];

        instructions.Add(CilOpCodes.Ldarg_0);
        instructions.Add(CilOpCodes.Switch, cases.Select(ICilLabel (one) => one.CreateLabel()).ToList());
        instructions.Add(none);
        instructions.Add(CilOpCodes.Ret);
        foreach (var load in cases)
        {
            instructions.Add(load);
            instructions.Add(CilOpCodes.Conv_U8);
            instructions.Add(CilOpCodes.Ret);
        }

        entry.CilMethodBody = body;
    }

    private static void WritePairs(MethodDefinition pairs, int count)
    {
        var body = new CilMethodBody();
        body.Instructions.Add(CilOpCodes.Ldc_I4, count);
        body.Instructions.Add(CilOpCodes.Ret);
        pairs.CilMethodBody = body;
    }

    private static void WriteHandle(MethodDefinition handle, IReadOnlyList<MethodDefinition> sides)
    {
        if (sides.Count == 0) return;

        var body = new CilMethodBody();
        var instructions = body.Instructions;
        List<CilInstruction> cases = [.. sides.Select(side => new CilInstruction(CilOpCodes.Ldtoken, side))];

        instructions.Add(CilOpCodes.Ldarg_0);
        instructions.Add(CilOpCodes.Switch, cases.Select(ICilLabel (one) => one.CreateLabel()).ToList());
        instructions.Add(CilOpCodes.Ldtoken, sides[0]);
        instructions.Add(CilOpCodes.Ret);
        foreach (var load in cases)
        {
            instructions.Add(load);
            instructions.Add(CilOpCodes.Ret);
        }

        handle.CilMethodBody = body;
    }

    private static void Copy(ModuleDefinition module, MethodDefinition original, MethodDefinition pair)
    {
        // The cloner finds branch targets by offset.
        original.CilMethodBody!.Instructions.CalculateOffsets();
        var cloned = new MemberCloner(module).Include(original).Clone().GetClonedMember(original);
        var body = cloned.CilMethodBody!;
        foreach (var instruction in body.Instructions)
            if (ReferenceEquals(instruction.Operand, cloned))
                instruction.Operand = original;

        cloned.CilMethodBody = null;
        pair.CilMethodBody = body;
    }

    private static bool Matches(CilMethodBody original, CilMethodBody pair)
    {
        var mine = original.Instructions;
        var theirs = pair.Instructions;
        if (mine.Count != theirs.Count || original.LocalVariables.Count != pair.LocalVariables.Count) return false;

        mine.CalculateOffsets();
        theirs.CalculateOffsets();
        for (var at = 0; at < mine.Count; at++)
        {
            var one = mine[at];
            var other = theirs[at];
            if (one.OpCode != other.OpCode || one.Offset != other.Offset) return false;
            if (!CilFlow.Targets(one).SequenceEqual(CilFlow.Targets(other))) return false;

            var same = (one.Operand, other.Operand) switch
            {
                (CilLocalVariable local, CilLocalVariable copy) => local.Index == copy.Index,
                (Parameter parameter, Parameter copy) => parameter.Index == copy.Index,
                (ICilLabel, ICilLabel) => true,
                (null, null) => true,
                (MemberReference member, MemberReference copy) => SignatureComparer.Default.Equals(member, copy),
                var (left, right) => ReferenceEquals(left, right) || Equals(left, right) || CilFlow.Targets(one).Any()
            };
            if (!same) return false;
        }

        return true;
    }
}
