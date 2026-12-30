using System.Text;
using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using CyutieVM.Core.Compile.Fallbacks;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Front.Generics;
using CyutieVM.Core.Generate.Lift;

namespace CyutieVM.Core.Compile;

internal sealed partial class Compiler
{
    private readonly HashSet<Instantiation> _refusedInstantiations = [];

    public FallbackOutcome CompileModuleWithFallback(
        CompileRequest request,
        FallbackOutcome? resumed = null,
        IReadOnlyList<IReadOnlyList<MethodDefinition>>? foreseen = null)
    {
        var fallen = new List<MethodDefinition>(resumed?.FellBack ?? []);
        var kept = new HashSet<MethodDefinition>(fallen, ReferenceEqualityComparer.Instance);
        var survivors = new List<MethodDefinition>(request.Methods.Where(method => !kept.Contains(method)));
        var reasons = new Dictionary<MethodDefinition, string>(
            resumed?.Reasons ?? new Dictionary<MethodDefinition, string>(), ReferenceEqualityComparer.Instance);
        List<IReadOnlyList<MethodDefinition>> demotions = [.. resumed?.Demotions ?? []];

        // Methods kept by an earlier outcome stay kept with their reasons.
        if (resumed is null) Meaning.Retries();

        // A blob caller reaches these through the syscall table. A callee with no body such as an abstract slot is left
        // out and its caller still refuses.
        var outbound = new HashSet<MethodDefinition>(
            request.RenamedBodyMethods ?? new HashSet<MethodDefinition>(), ReferenceEqualityComparer.Instance);
        outbound.UnionWith(fallen.Where(method => request.NeverCrossable?.Contains(method) != true));

        var laid = request.SlotOrder ?? request.Methods;
        var loop = new FallbackLoop(survivors, fallen, reasons, outbound, request);
        List<MethodDefinition> below = [];
        foreach (var keptMethod in outbound.ToArray())
            below.AddRange(KeepFilterCallees(loop, keptMethod));

        if (below.Count > 0) demotions.Add(below);
        if (resumed is null)
            foreach (var foreseenPass in foreseen ?? [])
            {
                var requested = new HashSet<MethodDefinition>(
                    foreseenPass.Where(survivors.Contains), ReferenceEqualityComparer.Instance);
                if (requested.Count == 0) continue;

                var refusals = Refusals(() => CompileModuleWithLayout(
                    request with { Methods = survivors, SlotOrder = laid }, tagFailures: true, outbound, requested));
                var moved = Move(loop, [.. refusals.Where(signal => requested.Contains(signal.Method))]);
                if (moved.Count > 0) demotions.Add(moved);
            }

        // Each pass moves the refused methods or instantiations to the fallback set. Moved methods keep their slots. A
        // pass that removes nothing throws to avoid looping forever.
        while (true)
        {
            ProgramLayout? compiled = null;
            var refusals = Refusals(() => compiled = CompileModuleWithLayout(
                request with { Methods = survivors, SlotOrder = laid }, tagFailures: true, outbound));
            if (compiled is not null)
                return new FallbackOutcome
                {
                    Program = compiled.Compiled, FellBack = fallen, Reasons = reasons, Demotions = demotions
                };

            var moved = Move(loop, refusals);
            if (moved.Count > 0) demotions.Add(moved);
        }
    }

    private static IReadOnlyList<MethodFallbackSignal> Refusals(Action pass)
    {
        try
        {
            pass();

            return [];
        }
        catch (MethodFallbackSignal signal)
        {
            return [signal];
        }
        catch (PassRefusals refused)
        {
            return refused.Signals;
        }
    }

    private static bool CallsAny(
        IReadOnlyDictionary<MethodDefinition, IReadOnlyList<MethodDefinition>> graph,
        MethodDefinition caller,
        IReadOnlySet<MethodDefinition> callees)
    {
        return graph.TryGetValue(caller, out var called) && called.Any(callees.Contains);
    }

    private List<MethodDefinition> Move(FallbackLoop loop, IReadOnlyList<MethodFallbackSignal> refusals)
    {
        var moved = new HashSet<MethodDefinition>(ReferenceEqualityComparer.Instance);
        List<MethodDefinition> methods = [];
        foreach (var signal in refusals)
        {
            if (moved.Count > 0
                && (loop.Request.CallGraph is not { } graph || CallsAny(graph, signal.Method, moved)))
                continue;

            if (Demote(signal, loop))
            {
                methods.Add(signal.Method);
                var below = KeepFilterCallees(loop, signal.Method);
                methods.AddRange(below);
                moved.UnionWith(below);
            }

            moved.Add(signal.Method);
        }

        return methods;
    }

    private bool Demote(MethodFallbackSignal signal, FallbackLoop loop)
    {
        if (ReferenceEquals(signal.Method, loop.Survivors[0]))
            throw new UnsupportedIlException(signal.Inner.Instruction,
                "The entry method uses IL the VM cannot yet virtualize; a virtualizable entry is required.",
                WithKeptReasons(signal.Inner, loop.Reasons));

        if (signal.Instantiation is { } refused)
        {
            if (!_refusedInstantiations.Add(refused))
                throw new InvalidOperationException(
                    "The compile refused one instantiation twice and retrying cannot make progress. "
                    + $"'{signal.Method.Name}' is specialized from it.",
                    signal.Inner);

            return false;
        }

        if (!loop.Survivors.Remove(signal.Method))
            throw new InvalidOperationException(
                $"The compile refused '{signal.Method.Name}' and owns no slot to demote it from. Retrying cannot make "
                + "progress. A refusal that names a method must name one this compile owns and any other refusal must "
                + "name what it was built from.",
                signal.Inner);

        loop.Fallen.Add(signal.Method);
        loop.Reasons[signal.Method] = signal.Inner.Message;
        if (LiftRefusalOf(signal.Inner) is { } declined)
            Meaning.RecordClrMethod(signal.Method.FullName, declined.Message);
        if (loop.Request.NeverCrossable?.Contains(signal.Method) != true)
            loop.Outbound.Add(signal.Method);

        return true;
    }

    private List<MethodDefinition> KeepFilterCallees(FallbackLoop loop, MethodDefinition kept)
    {
        List<MethodDefinition> moved = [];
        if (_engine.Accepts.RaiseInFinally || !HasHandler(kept, CilExceptionHandlerType.Filter)) return moved;

        var graph = loop.Request.CallGraph ?? BuildInternalCallGraph(loop.Request.SlotOrder ?? loop.Request.Methods);
        var seen = new HashSet<MethodDefinition>(ReferenceEqualityComparer.Instance) { kept };
        var work = new Stack<MethodDefinition>();
        work.Push(kept);
        while (work.Count > 0)
        {
            if (!graph.TryGetValue(work.Pop(), out var callees)) continue;

            foreach (var callee in callees)
            {
                if (!seen.Add(callee)) continue;

                work.Push(callee);
                if (!HasHandler(callee, CilExceptionHandlerType.Finally) && !HasHandler(callee, CilExceptionHandlerType.Fault))
                    continue;

                if (loop.Survivors.Count > 0 && ReferenceEquals(loop.Survivors[0], callee)) continue;
                if (!loop.Survivors.Remove(callee)) continue;

                loop.Fallen.Add(callee);
                loop.Reasons[callee] =
                    $"A finally below '{kept.Name}' would run before the filter that method keeps as CLR code.";
                if (loop.Request.NeverCrossable?.Contains(callee) != true) loop.Outbound.Add(callee);
                moved.Add(callee);
            }
        }

        return moved;
    }

    private static bool HasHandler(MethodDefinition method, CilExceptionHandlerType kind)
    {
        return method.CilMethodBody is { } body && body.ExceptionHandlers.Any(handler => handler.HandlerType == kind);
    }

    private static MeaningLiftRefusal? LiftRefusalOf(Exception refused)
    {
        for (var cause = refused.InnerException; cause is not null; cause = cause.InnerException)
            if (cause is MeaningLiftRefusal declined)
                return declined;

        return null;
    }

    // Adds why a method was kept as CLR code when the cause refers to it.
    private static Exception WithKeptReasons(
        UnsupportedIlException refusal, Dictionary<MethodDefinition, string> reasons)
    {
        Exception cause = refusal;
        while (cause.InnerException is { } inner) cause = inner;

        // A reason may refer to another kept method. Follow the chain to the first one.
        var told = new StringBuilder(cause.Message);
        HashSet<MethodDefinition> named = new(ReferenceEqualityComparer.Instance);
        bool grew;
        do
        {
            grew = false;
            foreach (var (method, reason) in reasons)
            {
                if (named.Contains(method) || !Names(told.ToString(), method)) continue;

                told.Append($" '{method.FullName}' is kept as CLR code because {reason}");
                named.Add(method);
                grew = true;
            }
        } while (grew);

        return named.Count == 0 ? refusal : new UnsupportedIlException(refusal.Instruction, told.ToString());
    }

    // A refusal at a call site refers to its callee by type and name alone.
    private static bool Names(string told, MethodDefinition method)
    {
        return told.Contains(method.FullName, StringComparison.Ordinal)
               || told.Contains($"{method.DeclaringType?.FullName}::{method.Name}", StringComparison.Ordinal);
    }

    private sealed record FallbackLoop(
        List<MethodDefinition> Survivors,
        List<MethodDefinition> Fallen,
        Dictionary<MethodDefinition, string> Reasons,
        HashSet<MethodDefinition> Outbound,
        CompileRequest Request);

    private sealed class PassRefusals : Exception
    {
        public PassRefusals(IReadOnlyList<MethodFallbackSignal> signals)
            : base(signals[0].Message, signals[0])
        {
            Signals = signals;
        }

        /// <summary>Gets the refusals in layout order.</summary>
        public IReadOnlyList<MethodFallbackSignal> Signals { get; }
    }

    private sealed class MethodFallbackSignal : Exception
    {
        public MethodFallbackSignal(MethodDefinition method, UnsupportedIlException inner)
            : this(method, null, inner)
        {
        }

        public MethodFallbackSignal(
            MethodDefinition method, Instantiation? instantiation, UnsupportedIlException inner)
            : base(inner.Message, inner)
        {
            Method = method;
            Instantiation = instantiation;
            Inner = inner;
        }

        public MethodDefinition Method { get; }

        /// <summary>Gets the instantiation to deny a slot. It is <c>null</c> when the method falls back.</summary>
        public Instantiation? Instantiation { get; }

        public UnsupportedIlException Inner { get; }
    }
}
