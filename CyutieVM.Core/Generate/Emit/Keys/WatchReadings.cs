using System.Buffers.Binary;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Compile.Calls;
using CyutieVM.Core.Compile.Injection.Extensions;
using CyutieVM.Core.Generate.Emit.Host;

namespace CyutieVM.Core.Generate.Emit.Keys;

/// <summary>The readings of the process an engine runs in.</summary>
internal sealed class WatchReadings
{
    private const string Purpose = "process-watch";

    /// <summary>The fewest looks a site takes.</summary>
    private const int LeastLooks = 4;

    /// <summary>The routines one look takes beside a method of the framework.</summary>
    private const int RoutinesAtOnce = WatchSite.AtOnce - 1;

    /// <summary>The share of the routines one site looks at while there are not enough looks for all.</summary>
    private const int Share = 2;

    /// <summary>
    ///     The looks per routine an engine starts with. Protection adds routines and a site may lie in a routine that
    ///     never runs.
    /// </summary>
    private const int LooksForEach = 6;

    private static readonly string[] Variables =
    [
        "CORECLR_ENABLE_PROFILING", "COR_ENABLE_PROFILING", "CORECLR_PROFILER", "DOTNET_PROFILER",
        "DOTNET_STARTUP_HOOKS", "COMPlus_STARTUP_HOOKS", "DOTNET_EnableEventPipe", "COMPlus_EnableEventPipe",
        "DOTNET_ForceEnc", "COMPlus_ForceEnc", "DOTNET_AltJitName", "COMPlus_AltJitName", "DOTNET_AltJit",
        "DOTNET_JitStdOutFile", "COMPlus_JitStdOutFile", "DOTNET_JitDisasm", "DOTNET_JitDisasmSummary",
        "LD_PRELOAD", "LD_AUDIT"
    ];

    // A hook would answer for these or learn the most from them. None of them ends with a call because the runtime may
    // compile that into a jump.
    private static readonly MethodBase[] Framework =
    [
        typeof(Stopwatch).GetMethod(nameof(Stopwatch.GetTimestamp))!,
        typeof(MethodBase).GetMethod(nameof(MethodBase.GetMethodFromHandle), [typeof(RuntimeMethodHandle)])!,
        typeof(FieldInfo).GetMethod(nameof(FieldInfo.GetFieldFromHandle), [typeof(RuntimeFieldHandle)])!,
        typeof(Environment).GetMethod(nameof(Environment.GetEnvironmentVariables), [])!,
        typeof(Marshal).GetMethod(nameof(Marshal.ReadByte), [typeof(nint), typeof(int)])!,
        typeof(Marshal).GetMethod(nameof(Marshal.ReadInt32), [typeof(nint), typeof(int)])!,
        typeof(Marshal).GetMethod(nameof(Marshal.ReadInt64), [typeof(nint), typeof(int)])!,
        typeof(Buffer).GetMethod(nameof(Buffer.BlockCopy))!,
        typeof(string).GetMethod(nameof(string.Concat), [typeof(string), typeof(string)])!,
        typeof(File).GetMethod(nameof(File.ReadAllBytes), [typeof(string)])!
    ];

    private readonly IlTarget _target;
    private readonly KeySchedule _keys;
    private readonly IReadOnlyDictionary<ProcessWatch, MethodDefinition> _looks;
    private readonly IReadOnlyList<string> _assemblies;
    private readonly RunWordProof? _word;
    private readonly CallForms _calls;
    private readonly List<WatchSite> _sites = [];
    private readonly List<CilInstruction> _once = [];
    private readonly List<CilInstruction> _again = [];
    private readonly IReadOnlyList<IMethodDescriptor> _framework;
    private int _expected;

    public WatchReadings(
        IlTarget target, KeySchedule keys, IReadOnlyDictionary<ProcessWatch, MethodDefinition> looks,
        IReadOnlyList<string> expected, RunWordProof? word, CallForms calls)
    {
        _assemblies = expected;
        _word = word;
        _target = target;
        _keys = keys;
        _looks = looks;
        _calls = calls;
        _framework = [.. Framework.Select(target.Holder.DeclaringModule!.DefaultImporter.ImportMethod)];
    }

    public IReadOnlyList<WatchSite> Sites => _sites;

    /// <summary>Gets how many sites look for something other than the random value of the run.</summary>
    public int Looks { get; private set; }

    public IEnumerable<ProcessWatch> Kinds => _looks.Keys.Order();

    /// <summary>
    ///     Gets the method that takes the processor breakpoints of the calling thread. It is <c>null</c> when the
    ///     engine leaves them alone.
    /// </summary>
    public MethodDefinition? TakesBreakpoints => _looks.GetValueOrDefault(ProcessWatch.Breakpoints);

    public int Watched { get; private set; }

    public int Routines { get; private set; }

    /// <summary>States how many routines the engine has. Call this before any site is drawn.</summary>
    public void Expect(int routines)
    {
        _expected = Math.Max(_expected, routines);
    }

    /// <summary>
    ///     Deals the routines of the engine out to the sites. It runs again after the last change to the routines.
    /// </summary>
    public void Deal(IReadOnlyList<TypeDefinition> types, IReadOnlySet<MethodDefinition> unreached, bool isLast)
    {
        if (_once.Count == 0) return;

        var routines = types.Methods()
            .Where(method => method.CilMethodBody is not null && !unreached.Contains(method)).ToList();
        if (isLast) ReturnAfterCalls(routines);

        var watched = routines.Where(CanWatch).ToList();
        if (watched.Count == 0) return;

        // One kind of site goes through the routines from the first one and the other from the last.
        for (var at = 0; at < _once.Count; at++) _once[at].Operand = watched[at % watched.Count];
        for (var at = 0; at < _again.Count; at++) _again[at].Operand = watched[^(1 + at % watched.Count)];

        Watched = Math.Min(watched.Count, _once.Count);
        Routines = routines.Count;
    }

    /// <summary>
    ///     Moves half of the looks at a moved routine to its new place. The others stay on what was left behind.
    /// </summary>
    public void Follow(IReadOnlyDictionary<MethodDefinition, MethodDefinition> moves)
    {
        HashSet<MethodDefinition> followed = new(ReferenceEqualityComparer.Instance);
        foreach (var take in _sites.SelectMany(site => site.Taken))
        {
            if (take.Operand is not MethodDefinition routine || !moves.TryGetValue(routine, out var moved)) continue;

            if (followed.Remove(routine)) continue;

            take.Operand = moved;
            followed.Add(routine);
        }
    }

    /// <summary>
    ///     Throws if a watched routine ends with a call. The runtime can compile that into a jump that looks like a
    ///     hook.
    /// </summary>
    public void Verify()
    {
        var watched = _sites.SelectMany(site => site.Taken).Select(take => take.Operand).OfType<MethodDefinition>();
        foreach (var routine in watched.Distinct())
            if (routine.CilMethodBody is { } body && EndsWithCall(body))
                throw new EmissionException($"{routine.Name} is looked at for a hook and ends with a call.");
    }

    public WatchSite Add(ProcessWatch watch, bool repeats)
    {
        var drawn = Draw();
        var form = FactSite.FormOf(drawn);
        Looks++;

        var opens = watch is ProcessWatch.Opened;
        var again = opens && repeats && _again.Count < _once.Count;
        return Add(
            drawn,
            _calls.Copy(_looks[watch], form),
            opens ? Take(BinaryPrimitives.ReadInt32LittleEndian(drawn.AsSpan(FactSite.DrawnBytes)), again) : [],
            NamesFor(watch, form.Hash),
            again ? ReadingFields.Known(_target) : null);
    }

    /// <summary>Draws a site for a body written after the routines are final.</summary>
    public WatchSite AddSettled(ProcessWatch watch, IEnumerable<MethodDefinition> routines)
    {
        var drawn = Draw();
        var form = FactSite.FormOf(drawn);
        var looks = _calls.Copy(_looks[watch], form);
        Looks++;

        List<CilInstruction> taken = [];
        if (watch is ProcessWatch.Opened)
        {
            var called = routines.Concat(Reached([looks])).Distinct().ToList();
            ReturnAfterCalls(called);
            var watched = called.Where(CanWatch).ToList();
            var draw = new Random(BinaryPrimitives.ReadInt32LittleEndian(drawn.AsSpan(FactSite.DrawnBytes)));
            for (var at = 0; at < watched.Count; at += RoutinesAtOnce)
            {
                taken.Add(new CilInstruction(CilOpCodes.Ldtoken, _framework[draw.Next(_framework.Count)]));
                for (var next = at; next < at + RoutinesAtOnce; next++)
                    taken.Add(new CilInstruction(CilOpCodes.Ldtoken, watched[next % watched.Count]));
            }
        }

        var site = new WatchSite(ReadingFields.Known(_target), drawn)
        {
            Looks = looks,
            Taken = taken,
            Names = NamesFor(watch, form.Hash)
        };
        _sites.Add(site);

        return site;
    }

    /// <summary>Returns the given methods and all engine methods they reach through calls.</summary>
    public static IReadOnlyCollection<MethodDefinition> Reached(IEnumerable<MethodDefinition> methods)
    {
        HashSet<MethodDefinition> reached = [.. methods];
        Queue<MethodDefinition> pending = new(reached);
        while (pending.TryDequeue(out var method))
            foreach (var called in Called(method))
                if (reached.Add(called))
                    pending.Enqueue(called);

        return reached;
    }

    /// <summary>Draws a site that checks the random value of the run.</summary>
    public WatchSite AddRunWord()
    {
        var drawn = Draw();
        var word = _word ?? throw new EmissionException("This engine draws no value for the run.");

        return Add(drawn, word.WriteCheck(FactSite.FormOf(drawn).Hash), [], null, null);
    }

    // The runtime reaches a method of a structure through a stub that ends with a jump.
    private static bool CanWatch(MethodDefinition method)
    {
        var type = method.DeclaringType!;

        return method.GenericParameters.Count == 0
               && type.GenericParameters.Count == 0
               && (method.IsStatic || !type.IsValueType)
               && !EndsWithCall(method.CilMethodBody!);
    }

    // A nop between a call and a return keeps the call from becoming a jump. Recursive calls must stay jumps or the
    // stack grows with every round.
    private static void ReturnAfterCalls(IEnumerable<MethodDefinition> methods)
    {
        var ending = methods.Where(method => EndsWithCall(method.CilMethodBody!)).ToList();
        var calls = Reached(ending).ToDictionary(
            method => method, method => (IReadOnlyList<MethodDefinition>)[.. Called(method).Distinct()]);
        var recursive = RecursiveMethods.Find(calls);

        foreach (var method in ending)
            if (!recursive.Contains(method))
                ReturnAfterCalls(method.CilMethodBody!);
    }

    private static void ReturnAfterCalls(CilMethodBody body)
    {
        var code = body.Instructions;
        for (var at = code.Count - 1; at > 0; at--)
        {
            if (code[at].OpCode.Code is not CilCode.Ret) continue;
            if (code[at - 1].OpCode.FlowControl is not CilFlowControl.Call) continue;

            if (at > 1 && code[at - 2].OpCode.Code is CilCode.Tailcall) code[at - 2].ReplaceWithNop();

            code.Insert(at, new CilInstruction(CilOpCodes.Nop));
        }

        code.CalculateOffsets();
    }

    // The compiler can turn a call before a return into a jump as a hook does.
    private static bool EndsWithCall(CilMethodBody body)
    {
        for (var at = 1; at < body.Instructions.Count; at++)
            if (body.Instructions[at].OpCode.Code is CilCode.Ret
                && body.Instructions[at - 1].OpCode.FlowControl is CilFlowControl.Call)
                return true;

        return false;
    }

    // A withdrawn routine has no type but others may still refer to it.
    private static IEnumerable<MethodDefinition> Called(MethodDefinition method)
    {
        return (method.CilMethodBody?.Instructions ?? Enumerable.Empty<CilInstruction>())
            .Select(instruction => instruction.Operand).OfType<MethodDefinition>()
            .Where(called => called is { CilMethodBody: not null, DeclaringType: not null });
    }

    private FieldDefinition? NamesFor(ProcessWatch watch, HashForm form)
    {
        return watch switch
        {
            ProcessWatch.Started => NamesOf([.. Variables.Select(name => name.ToUpperInvariant())], form),
            ProcessWatch.Loaded => NamesOf(_assemblies, form),
            _ => null
        };
    }

    private byte[] Draw()
    {
        return _keys.Subkey($"{Purpose}/{_sites.Count}/v1", FactSite.DrawnBytes + sizeof(int));
    }

    private WatchSite Add(
        byte[] drawn, MethodDefinition looks, IReadOnlyList<CilInstruction> taken, FieldDefinition? names,
        FieldDefinition? visits)
    {
        var site = new WatchSite(ReadingFields.Known(_target), drawn)
        {
            Looks = looks,
            Taken = taken,
            Names = names,
            Visits = visits
        };
        _sites.Add(site);

        return site;
    }

    // Each look takes a framework method and then engine routines that are dealt out later.
    private List<CilInstruction> Take(int seed, bool again)
    {
        var dealt = again ? _again : _once;
        var looks = dealt.Count < LooksForEach * _expected
            ? Math.Max(LeastLooks, _expected / (Share * RoutinesAtOnce) + 1)
            : LeastLooks;

        var draw = new Random(seed);
        List<CilInstruction> taken = [];
        for (var look = 0; look < looks; look++)
        {
            taken.Add(new CilInstruction(CilOpCodes.Ldtoken, _framework[draw.Next(_framework.Count)]));
            for (var routine = 0; routine < RoutinesAtOnce; routine++)
            {
                var take = new CilInstruction(CilOpCodes.Ldtoken, _looks[ProcessWatch.Opened]);
                taken.Add(take);
                dealt.Add(take);
            }
        }

        return taken;
    }

    private FieldDefinition NamesOf(IReadOnlyList<string> texts, HashForm form)
    {
        var names = DataRecord.Declare(_target, texts.Count * sizeof(long));
        var data = new byte[texts.Count * sizeof(long)];
        for (var at = 0; at < texts.Count; at++)
            BinaryPrimitives.WriteUInt64LittleEndian(
                data.AsSpan(at * sizeof(long)), texts[at].Aggregate(0UL, (hash, letter) => form.Of(hash, letter)));

        names.FieldRva = new AsmResolver.DataSegment(data);

        return names;
    }
}
