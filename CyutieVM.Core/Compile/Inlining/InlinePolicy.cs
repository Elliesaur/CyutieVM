using AsmResolver.DotNet;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Compile.Calls;
using CyutieVM.Core.Compile.Scheduling;
using MethodImplAttributes = AsmResolver.PE.DotNet.Metadata.Tables.MethodImplAttributes;

namespace CyutieVM.Core.Compile.Inlining;

/// <summary>Determines which methods may be inlined.</summary>
internal sealed class InlinePolicy
{
    public const int DefaultMaxCalleeInstructions = 64;

    /// <summary>The most instructions that inlining may add to one block.</summary>
    public const int MaxInlineCallerGrowth = 512;

    /// <summary>The budget for a callee marked for aggressive inlining.</summary>
    public const int MaxInlineCalleeSize = 256;

    private readonly IReadOnlyDictionary<MethodDefinition, IReadOnlyList<MethodDefinition>> _callGraph;

    private readonly HashSet<string> _guardedNames;
    private readonly int _maxAggressiveCalleeInstructions;
    private readonly int _maxCalleeInstructions;
    private readonly HashSet<MethodDefinition> _recursive;
    private readonly HashSet<MethodDefinition> _reflectionTargets;
    private readonly CompileReads? _reads;

    public InlinePolicy(
        IReadOnlyDictionary<MethodDefinition, IReadOnlyList<MethodDefinition>> callGraph,
        int maxCalleeInstructions = DefaultMaxCalleeInstructions,
        int maxAggressiveCalleeInstructions = MaxInlineCalleeSize,
        IReadOnlyCollection<string>? guarded = null)
    {
        _guardedNames = guarded is null ? [] : new HashSet<string>(guarded, StringComparer.Ordinal);
        _callGraph = callGraph;
        _maxCalleeInstructions = maxCalleeInstructions;
        _maxAggressiveCalleeInstructions = maxAggressiveCalleeInstructions;
        _reflectionTargets = CollectReflectionTargets(callGraph.Keys);
        _recursive = RecursiveMethods.Find(callGraph);
    }

    private InlinePolicy(InlinePolicy read, CompileReads reads)
    {
        _callGraph = read._callGraph;
        _guardedNames = read._guardedNames;
        _maxAggressiveCalleeInstructions = read._maxAggressiveCalleeInstructions;
        _maxCalleeInstructions = read._maxCalleeInstructions;
        _recursive = read._recursive;
        _reflectionTargets = read._reflectionTargets;
        _reads = reads;
    }

    /// <summary>Determines whether <paramref name="callee" /> may be inlined. Any doubt returns <c>false</c>.</summary>
    public bool IsEligible(MethodDefinition? callee, CallSiteKind callsite)
    {
        if (_reads is not null)
            return _reads.Read(
                sources => sources.Inlining?.IsEligible(callee, callsite) == true ? sources.BodyOf(callee) : null,
                static spliced => spliced ?? "not inlined") is not null;

        if (callee is null)
            return false;

        // Inlining a guarded method would leave an unencrypted copy of its code in the caller.
        if (_guardedNames.Count > 0 && callee.FullName is { } name && _guardedNames.Contains(name))
            return false;

        if (callsite != CallSiteKind.ResolvedCall)
            return false;

        if (callee.IsAbstract)
            return false;
        if (callee.CilMethodBody is not { } body)
            return false;

        if ((callee.ImplAttributes & MethodImplAttributes.NoInlining) != 0)
            return false;

        if ((callee.ImplAttributes & (MethodImplAttributes.InternalCall | MethodImplAttributes.Native |
                                      MethodImplAttributes.Runtime)) != 0)
            return false;

        if (_reflectionTargets.Contains(callee))
            return false;

        if (_recursive.Contains(callee))
            return false;

        // A callee outside the call graph cannot be checked for recursion or reflection.
        if (!_callGraph.ContainsKey(callee))
            return false;

        // Math.Max keeps the attribute from lowering the budget.
        var budget = (callee.ImplAttributes & MethodImplAttributes.AggressiveInlining) != 0
            ? Math.Max(_maxCalleeInstructions, _maxAggressiveCalleeInstructions)
            : _maxCalleeInstructions;
        if (body.Instructions.Count > budget)
            return false;

        return true;
    }

    /// <summary>Determines whether any <c>ldtoken</c> in the known universe refers to this method.</summary>
    public bool IsReflectionTarget(MethodDefinition method)
    {
        if (_reads is not null)
            return _reads.Read(sources => sources.Inlining?.IsReflectionTarget(method) == true);

        return _reflectionTargets.Contains(method);
    }

    /// <summary>Creates a view of this policy that records every query made of it.</summary>
    public InlinePolicy Reading(CompileReads reads)
    {
        return new InlinePolicy(this, reads);
    }

    private static HashSet<MethodDefinition> CollectReflectionTargets(IEnumerable<MethodDefinition> universe)
    {
        var targets = new HashSet<MethodDefinition>(ReferenceEqualityComparer.Instance);
        foreach (var method in universe)
        {
            if (method.CilMethodBody is not { } body)
                continue;
            foreach (var ins in body.Instructions)
                if (ins.OpCode.Code == CilCode.Ldtoken)
                    AddReflectedMethod(ins.Operand, targets);
        }

        return targets;
    }

    private static void AddReflectedMethod(object? operand, HashSet<MethodDefinition> targets)
    {
        switch (operand)
        {
            case MethodDefinition m:
                targets.Add(m);
                break;
            case MethodSpecification ms:
                AddReflectedMethod(ms.Method, targets);
                break;
        }
    }
}
