using AsmResolver.DotNet;
using CyutieVM.Core.Compile.ExceptionHandling;
using CyutieVM.Core.Compile.Injection;
using CyutieVM.Core.Compile.Injection.Extensions;
using CyutieVM.Core.Compile.Inlining;
using CyutieVM.Core.Compile.Shaping.Blocks;
using CyutieVM.Core.EGraph.Extraction;
using CyutieVM.Core.Front.Analysis;

namespace CyutieVM.Core.Compile.Shaping.Engine;

internal sealed class RoundTripServices
{
    private readonly IReadOnlySet<MethodDefinition> _hot;
    private readonly IReadOnlySet<MethodDefinition> _writtenMethods;
    private readonly int _pass;

    private RoundTripServices(
        IReadOnlySet<MethodDefinition> callees,
        ExceptionTypeTable exceptions,
        InlinePolicy inlining,
        bool hardens,
        KeySchedule keys,
        double budget,
        IReadOnlySet<MethodDefinition> hot,
        IReadOnlySet<MethodDefinition> written,
        int pass)
    {
        Callees = callees;
        Exceptions = exceptions;
        Inlining = inlining;
        Hardens = hardens;
        Keys = keys;
        Budget = budget;
        _hot = hot;
        _writtenMethods = written;
        _pass = pass;
    }

    public KeySchedule Keys { get; }

    public double Budget { get; }

    public bool Offers(MethodDefinition method)
    {
        if (_pass == 0) return true;

        return !_hot.Contains(method) && !_writtenMethods.Contains(method);
    }

    public HardeningContext? Hardening(int index)
    {
        return Hardens ? new HardeningContext(Keys, index, Budget) : null;
    }

    /// <summary>Gets the methods of the copy a host call may bind.</summary>
    public IReadOnlySet<MethodDefinition> Callees { get; }

    public ExceptionTypeTable Exceptions { get; }

    public InlinePolicy Inlining { get; }

    public bool Hardens { get; }

    public BlockShaping? Shaping()
    {
        return Hardens
            ? BlockShaping.For(
                new CompileOptions { Keys = Keys, EnableProtection = true }, encodesConstants: true)
            : null;
    }

    public BlockShaping? SplicedShaping()
    {
        return Hardens
            ? BlockShaping.ForEncodingOnly(
                new CompileOptions { Keys = Keys, EnableProtection = true })
            : null;
    }

    public static RoundTripServices For(
        IReadOnlyList<TypeDefinition> injected, KeySchedule keys, bool hardening, int pass = 0,
        double? budget = null, IReadOnlySet<MethodDefinition>? written = null)
    {
        var bodies = injected.Bodies();

        return new RoundTripServices(
            new HashSet<MethodDefinition>(bodies, ReferenceEqualityComparer.Instance),
            ExceptionTypeTable.Build(bodies, keys.DiversificationSeed),
            new InlinePolicy(CallGraph.Build(bodies).Edges),
            hardening,
            keys,
            budget ?? new CompileOptions().HardeningBudget,
            HotBodies.Find(bodies),
            written ?? new HashSet<MethodDefinition>(ReferenceEqualityComparer.Instance),
            pass);
    }
}
