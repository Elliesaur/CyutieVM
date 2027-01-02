using System.Diagnostics.CodeAnalysis;
using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Providers.Activation;
using CyutieVM.Core.Generate.Providers.Store;
using CyutieVM.Core.Generate.Providers.Suspension;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Emit.Memory;

internal sealed class HeapAccess
{
    private const long ActivationSlack = 4096;

    private readonly IlTarget _target;
    private readonly ModuleDefinition _module;
    private readonly MethodDefinition _reads;
    private readonly MethodDefinition _puts;
    private readonly MethodDefinition? _opens;
    private readonly FormDescription _host;

    public HeapAccess(IlTarget target, EngineBuild build, MethodDefinition reads, MethodDefinition puts)
    {
        _target = target;
        _module = target.Holder.DeclaringModule
                  ?? throw new EmissionException("This target's holder belongs to no module.");
        _reads = reads;
        _puts = puts;
        _host = build.Description;
        if (RecordsSuspensions(out var form) && form.OpensOf(target) is { } opens) _opens = target.Expose(opens);
    }

    public IReadOnlyList<RootRun> Segments(HeapRange heap, IsolatedSpace? space)
    {
        var dynamic = Bound(LifetimeClass.Dynamic);
        List<(LifetimeClass Lifetime, long From, long To)> runs =
            [(LifetimeClass.Activation, 0, ActivationRead())];
        long below = 0;
        foreach (var word in new[] { heap.CursorAt, heap.LimitAt }.Where(at => at < heap.Cursor).Order())
        {
            runs.Add((LifetimeClass.Dynamic, below, Math.Min(word, dynamic)));
            below = word + 1;
        }

        runs.Add((LifetimeClass.Dynamic, below, Math.Min(heap.Cursor, dynamic)));
        runs.Add((LifetimeClass.Dynamic, heap.Limit, dynamic));
        runs = WithinClaims(runs, dynamic);

        IReadOnlyList<(long From, long Locations)> owned = space?.Owned ?? [];

        var running = Running(space is not null);
        List<RootRun> segments = [];
        foreach (var (lifetime, from, to) in runs)
        {
            if (running is null || running.Lifetime != lifetime)
            {
                Added(segments, lifetime, from, to, owned, null);

                continue;
            }

            var records = Math.Max(from, running.From);
            var past = Math.Min(to, running.To);
            if (records >= past)
            {
                Added(segments, lifetime, from, to, owned, null);

                continue;
            }

            Added(segments, lifetime, from, records, owned, null);
            Added(segments, lifetime, records, past, owned, running);
            Added(segments, lifetime, past, to, owned, null);
        }

        if (AddressableRange() is { } pointed)
        {
            if (running?.AddressableEndAt is null)
                throw new EmissionException(
                    "The Activation form claims a run its activations point into and declares no field saying "
                    + "how far it is written.");

            Added(segments, LifetimeClass.Dynamic, pointed.From, pointed.To, owned, null, pointedBy: running);
        }

        if (Granted() is { } grant)
            Added(
                segments, LifetimeClass.Dynamic, grant.From, grant.To, owned, null,
                new AllocatedSpan
                {
                    Above = DynamicRecordProvider.AllocatedAbove,
                    Below = DynamicRecordProvider.AllocatedBelow
                });

        return segments;
    }

    public void WriteStart(CilInstructionCollection il, RootRun run, CilLocalVariable? block)
    {
        il.Add(CilOpCodes.Ldc_I8, run.Allocated is null ? run.From : run.To);
        if (run.Allocated is not { } passed) return;

        _target.LoadState(il, passed.Below, block);
        il.Add(CilOpCodes.Sub);
    }

    public void WriteEnd(CilInstructionCollection il, RootRun run, CilLocalVariable? block)
    {
        il.Add(CilOpCodes.Ldc_I8, run.Allocated is null ? run.To : run.From);
        if (run.Allocated is not { } passed) return;

        _target.LoadState(il, passed.Above, block);
        il.Add(CilOpCodes.Add);
    }

    private (long From, long To)? AddressableRange()
    {
        if (!_host.Set.Needs(Requirement.Activation)
            || !_host.Chose(Requirement.Activation, ExplicitFrameBandProvider.Name)
            || ClaimedRun.Of(_host.Of(Requirement.Activation).Parameters) is not { Lifetime: LifetimeClass.Dynamic } claim)
            return null;

        return (claim.From, Math.Min(claim.From + claim.Locations, Bound(LifetimeClass.Dynamic)));
    }

    private (long From, long To)? Granted()
    {
        if (!RecordsSuspensions(out _)) return null;

        var chosen = _host.Of(Requirement.ExtentAndLifetime);
        if (FormCatalog.ProviderOf(chosen) is not IExtentAndLifetimeForm extent) return null;

        var dynamic = Bound(LifetimeClass.Dynamic);

        return (Math.Max(0, dynamic - extent.Granted(chosen.Parameters)), dynamic);
    }

    private bool RecordsSuspensions([NotNullWhen(true)] out DynamicRecordProvider? form)
    {
        form = _host.Set.Needs(Requirement.Suspension)
            ? FormCatalog.ProviderOf(_host.Of(Requirement.Suspension)) as DynamicRecordProvider
            : null;

        return form is not null;
    }

    private long ActivationRead()
    {
        var bound = Bound(LifetimeClass.Activation);
        if (!_host.Set.Needs(Requirement.Activation)
            || _host.Chose(Requirement.Activation, ExplicitFrameBandProvider.Name))
            return bound;

        return Math.Min(bound, _host.Set.Needed.Locations(LifetimeClass.Activation) + ActivationSlack);
    }

    private List<(LifetimeClass Lifetime, long From, long To)> WithinClaims(
        List<(LifetimeClass Lifetime, long From, long To)> runs, long dynamic)
    {
        if (!_host.Set.Needs(Requirement.ExtentAndLifetime)) return runs;

        List<(long From, long To)> held = [.. MemoryClear.Runs(_host, dynamic)];
        if (_host.Set.Needs(Requirement.Activation)
            && !_host.Chose(Requirement.Activation, ExplicitFrameBandProvider.Name)
            && ClaimedRun.Of(_host.Of(Requirement.Activation).Parameters) is { Lifetime: LifetimeClass.Dynamic } claim)
            held.Add((claim.From, claim.From + claim.Locations));

        held.Sort();
        List<(LifetimeClass Lifetime, long From, long To)> cut = [];
        foreach (var run in runs)
        {
            if (run.Lifetime != LifetimeClass.Dynamic)
            {
                cut.Add(run);

                continue;
            }

            foreach (var (from, to) in held)
            {
                var start = Math.Max(run.From, from);
                var end = Math.Min(run.To, to);
                if (start < end) cut.Add((LifetimeClass.Dynamic, start, end));
            }
        }

        return cut;
    }

    /// <summary>Returns a whole class as one run for a build whose entries share every location.</summary>
    public RootRun Whole(LifetimeClass lifetime)
    {
        List<RootRun> runs = [];
        Added(runs, lifetime, 0, Bound(lifetime), [], null);

        return runs.Count == 1
            ? runs[0]
            : throw new EmissionException($"The {lifetime} class is not one run a sweep reads whole.");
    }

    /// <summary>Returns the runs of the constant class that keep the host's results for the build's strings.</summary>
    public IReadOnlyList<RootRun> Constants(IsolatedSpace? space)
    {
        IReadOnlyList<(long From, long Locations)> owned = space?.Owned ?? [];

        List<RootRun> runs = [];
        Added(runs, LifetimeClass.Constant, 0, Bound(LifetimeClass.Constant), owned, null);

        return runs;
    }

    public void WriteRunningRecord(CilMethodBody body, RunningRecord running, CilLocalVariable? block)
    {
        LoadHeld(body, running.Lifetime, running.RecordAt, running.RecordIn, block);
        body.Instructions.Add(CilOpCodes.Ldc_I8, running.Origin);
        body.Instructions.Add(CilOpCodes.Add);
    }

    public void WriteDepth(CilMethodBody body, RunningRecord running, CilLocalVariable? block)
    {
        LoadHeld(body, running.Lifetime, running.DepthAt, running.DepthIn, block);
    }

    public void WriteField(
        CilMethodBody body, RunningRecord running, CilLocalVariable begins, long field, CilLocalVariable? block)
    {
        var at = Word(body);
        Moved(body.Instructions, begins, field);
        body.Instructions.Add(CilOpCodes.Stloc, at);
        Read(body, running.Lifetime, at, block);
    }

    /// <summary>Writes a read of the record that entered the one a local holds.</summary>
    public void WriteCaller(
        CilMethodBody body, RunningRecord running, CilLocalVariable begins, CilLocalVariable? block)
    {
        if (running.CallerIn is not { } named)
        {
            WriteField(body, running, begins, running.LinkAt, block);

            return;
        }

        var routine = _target.Routines.FirstOrDefault(one => string.Equals(one.Name, named, StringComparison.Ordinal))
                      ?? throw new EmissionException($"This target declares no routine '{named}'.");
        body.Instructions.Add(CilOpCodes.Ldloc, begins);
        if (block is not null) body.Instructions.Add(CilOpCodes.Ldloc, block);

        body.Instructions.Add(CilOpCodes.Call, _target.Expose(routine));
    }

    public void Read(CilMethodBody body, LifetimeClass lifetime, CilLocalVariable position, CilLocalVariable? block)
    {
        var il = body.Instructions;
        il.Add(CilOpCodes.Ldc_I8, StoredClasses.Ordinal(lifetime));
        il.Add(CilOpCodes.Ldloc, position);
        if (block is not null) il.Add(CilOpCodes.Ldloc, block);
        il.Add(CilOpCodes.Call, _reads);
    }

    /// <summary>Reads a position that may hold a reference. A word its form sealed is opened.</summary>
    public void ReadRoot(
        CilMethodBody body, LifetimeClass lifetime, CilLocalVariable position, CilLocalVariable? block)
    {
        if (_opens is not { } opens || lifetime is not LifetimeClass.Dynamic)
        {
            Read(body, lifetime, position, block);

            return;
        }

        var il = body.Instructions;
        il.Add(CilOpCodes.Ldloc, position);
        Read(body, lifetime, position, block);
        for (var extra = 2; extra < opens.Signature!.ParameterTypes.Count; extra++) il.Add(CilOpCodes.Ldnull);
        il.Add(CilOpCodes.Call, opens);
    }

    public void PutNothing(CilMethodBody body, CilLocalVariable position, CilLocalVariable? block)
    {
        var il = body.Instructions;
        il.Add(CilOpCodes.Ldc_I8, StoredClasses.Ordinal(LifetimeClass.Dynamic));
        il.Add(CilOpCodes.Ldloc, position);
        il.Add(CilOpCodes.Ldc_I8, 0L);
        if (block is not null) il.Add(CilOpCodes.Ldloc, block);
        il.Add(CilOpCodes.Call, _puts);
    }

    private void LoadHeld(
        CilMethodBody body, LifetimeClass lifetime, long? heldAt, string? heldIn, CilLocalVariable? block)
    {
        if (heldAt is { } position)
        {
            var at = Word(body);
            body.Instructions.Add(CilOpCodes.Ldc_I8, position);
            body.Instructions.Add(CilOpCodes.Stloc, at);
            Read(body, lifetime, at, block);

            return;
        }

        _target.LoadState(
            body.Instructions,
            heldIn ?? throw new EmissionException("An Activation form declares no location holding its value."),
            block);
    }

    private RunningRecord? Running(bool isolated)
    {
        if (!_host.Set.Needs(Requirement.Activation)) return null;

        var chosen = _host.Of(Requirement.Activation);
        if (FormCatalog.ProviderOf(chosen) is not IActivationForm form) return null;

        var running = form.RunningRecordOf(chosen.Parameters);
        if (!Found(running.RecordAt, running.RecordIn, isolated)) return null;
        if (!Found(running.DepthAt, running.DepthIn, isolated)) return null;

        return running;
    }

    private bool Found(long? heldAt, string? heldIn, bool isolated)
    {
        return heldAt is not null || (heldIn is not null && _target.HasState(heldIn, isolated));
    }

    private void Added(
        List<RootRun> segments,
        LifetimeClass lifetime,
        long from,
        long to,
        IReadOnlyList<(long From, long Locations)> owned,
        RunningRecord? running,
        AllocatedSpan? passed = null,
        RunningRecord? pointedBy = null)
    {
        if (to <= from) return;

        var first = HostAddress(lifetime, from);
        if (HostAddress(lifetime, to - 1) - first != to - 1 - from)
            throw new EmissionException(
                $"The {lifetime} class is not written contiguously from position {from} and a collection reads no run "
                + "of it as one.");

        List<RootRun> parts = [];
        Divided(parts, lifetime, from, to, first, owned);
        // The run must stay whole because the allocated amount is measured from both its ends.
        if (passed is not null)
        {
            if (parts is not [{ Owned: false }])
                throw new EmissionException(
                    $"The run '{passed.Above}' and '{passed.Below}' measure is divided or kept by each entry of its "
                    + "own but it is one run every entry shares.");

            parts[0] = new RootRun { Lifetime = lifetime, From = from, To = to, Owned = false, Allocated = passed };
        }

        if (pointedBy is not null)
            for (var at = 0; at < parts.Count; at++)
                parts[at] = new RootRun
                {
                    Lifetime = lifetime,
                    From = parts[at].From,
                    To = parts[at].To,
                    Owned = parts[at].Owned,
                    PointedBy = pointedBy
                };

        if (running is not null && parts.Count == 1)
            parts[0] = new RootRun
            {
                Lifetime = lifetime, From = from, To = to, Owned = parts[0].Owned, Running = running
            };

        segments.AddRange(parts);
    }

    private static void Divided(
        List<RootRun> segments,
        LifetimeClass lifetime,
        long from,
        long to,
        long first,
        IReadOnlyList<(long From, long Locations)> owned)
    {
        var at = from;
        while (at < to)
        {
            var address = first + (at - from);
            var past = to;
            var keeps = false;
            foreach (var (start, locations) in owned)
            {
                if (address >= start && address < start + locations)
                {
                    keeps = true;
                    past = Math.Min(to, at + (start + locations - address));

                    break;
                }

                if (start > address) past = Math.Min(past, at + (start - address));
            }

            segments.Add(new RootRun { Lifetime = lifetime, From = at, To = past, Owned = keeps });
            at = past;
        }
    }

    private static void Moved(CilInstructionCollection il, CilLocalVariable position, long by)
    {
        il.Add(CilOpCodes.Ldloc, position);
        if (by == 0) return;

        il.Add(CilOpCodes.Ldc_I8, by);
        il.Add(CilOpCodes.Add);
    }

    private CilLocalVariable Word(CilMethodBody body)
    {
        var local = new CilLocalVariable(_module.CorLibTypeFactory.UInt64);
        body.LocalVariables.Add(local);

        return local;
    }

    private long Bound(LifetimeClass lifetime)
    {
        return StoredClasses.ExtentOf(_host).Bound(lifetime, Parameters(_host));
    }

    private long HostAddress(LifetimeClass lifetime, long position)
    {
        return StoredClasses.ExtentOf(_host).AddressOf(lifetime, position, Parameters(_host));
    }

    private static FormParameters Parameters(FormDescription description)
    {
        return description.Of(Requirement.ExtentAndLifetime).Parameters;
    }
}
