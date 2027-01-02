using AsmResolver.DotNet;
using AsmResolver.DotNet.Cloning;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Compile.Injection;
using CyutieVM.Core.Compile.Injection.Extensions;
using CyutieVM.Core.Compile.Shaping.Engine;
using CyutieVM.Core.Generate.Emit.Keys;
using CyutieVM.Core.Generate.Emit.Memory;
using CyutieVM.Core.Vm;
using CyutieVM.Core.Vm.Crypto;

namespace CyutieVM.Core.Generate.Emit.Host;

/// <summary>Clones the written algorithms an artifact keeps and writes the callee of each host call to them.</summary>
internal sealed class AlgorithmClones
{
    /// <summary>The digest every kept algorithm is built on.</summary>
    public const string Digesting = "Blake2s";

    /// <summary>The derivation made of the digest at a work factor and its expansion.</summary>
    public const string Deriving = "SecretDerivation";

    /// <summary>The check of whether this process has a rewriting framework or a profiler.</summary>
    public const string Asking = "InstrumentationGuard";

    /// <summary>
    ///     The heap and its collector. Every allocation of a generated build takes its run from the heap.
    /// </summary>
    public const string Collecting = "CollectedHeap";

    /// <summary>What a collection reads to determine whether the thread holding one block is parked.</summary>
    public const string Current = "HeapState";

    /// <summary>Asks the runtime for facts about the module.</summary>
    public const string Stating = "RuntimeFacts";

    public const string Finding = "RuntimeMembers";

    public const string Watching = "RuntimeWatch";

    public const string Mapping = "ProcessMaps";

    public const string Peeking = "ProcessMemory";

    public const string Telling = "KernelFiles";

    public const string Calling = "WindowsFunctions";

    public const string WatchingCompiler = "CompilerWatch";

    public const string Opening = "LibraryFile";

    public const string Inspecting = "ModuleFile";

    public const string Paging = "MemoryPages";

    public const string Allotting = "CodeHeaps";

    public const string Remembering = "WrittenCode";

    public const string Seeing = "SeenHeap";

    public const string Guarding = "CodeFile";

    public const string Sharing = "SharedPages";

    public const string Breaking = "BreakpointWatch";

    public const string Decoding = "MachineCode";

    public const string Hearing = "JittedSize";

    /// <summary>The number of values one digest returns. Ordinals are reduced by it.</summary>
    public const long Words = 4;

    public const string Reading = "ImageBytes";

    private const string Tables = "<PrivateImplementationDetails>";

    private const int Places = 8;

    private const ulong Naming = 0x4B_45_50_54_4E_41_4D_45UL;

    private readonly TypeDefinition _holder;
    private readonly int _workFactor;
    private readonly MethodDefinition? _digest;
    private readonly MethodDefinition? _derive;
    private readonly MethodDefinition? _expand;

    private AlgorithmClones(
        IReadOnlyList<string> requested,
        IReadOnlyList<TypeDefinition> landed,
        TypeDefinition holder,
        int workFactor,
        MethodDefinition? digest,
        MethodDefinition? derive,
        MethodDefinition? expand,
        MethodDefinition? unmasks,
        MethodDefinition? refuses,
        IReadOnlyDictionary<RuntimeFact, MethodDefinition> states,
        (MethodDefinition OfType, MethodDefinition OfObject)? finds,
        MethodDefinition? hears,
        (MethodDefinition Before, MethodDefinition After)? rests,
        IReadOnlyDictionary<ImageWay, MethodDefinition> ways,
        IReadOnlyDictionary<ProcessWatch, MethodDefinition> watches,
        IReadOnlyDictionary<OfferKind, MethodDefinition> offers,
        ClonedHeap? heap)
    {
        Requested = requested;
        Landed = landed;
        _holder = holder;
        _workFactor = workFactor;
        _digest = digest;
        _derive = derive;
        _expand = expand;
        Unmasks = unmasks;
        Refuses = refuses;
        States = states;
        Finds = finds;
        Hears = hears;
        Rests = rests;
        ImageWays = ways;
        Watches = watches;
        Offers = offers;
        Heap = heap;
    }

    /// <summary>Gets the written types an artifact may carry.</summary>
    public static IReadOnlyList<string> Admitted { get; } =
        [Digesting, Deriving, Asking, Collecting, Current, Stating, Finding, Hearing, Reading, Watching, Decoding,
            WatchingCompiler, Mapping, Peeking, Telling, Calling, Opening, Inspecting, Paging, Allotting, Remembering,
            Seeing, Guarding, Sharing, Breaking];

    /// <summary>Gets the requested kept algorithms in the order they are named.</summary>
    public IReadOnlyList<string> Requested { get; }

    /// <summary>
    /// Gets the landed types that the kept algorithms are written in. The collected heap's types are excluded.
    /// </summary>
    public IReadOnlyList<TypeDefinition> Algorithms =>
        [.. Landed.Where(type => Heap is null || (!ReferenceEquals(type, Heap.Heap) && !ReferenceEquals(type, Heap.Current)))];

    /// <summary>Gets the algorithms and tables this clone added to the module.</summary>
    public IReadOnlyList<TypeDefinition> Landed { get; private set; }

    /// <summary>Gets the recovery that masked material is read back through.</summary>
    public MethodDefinition? Unmasks { get; }

    /// <summary>Gets the refusal an entry calls first. <c>null</c> means this build does not stop loudly.</summary>
    public MethodDefinition? Refuses { get; }

    /// <summary>Gets the methods that find a method by a hash of its name.</summary>
    public (MethodDefinition OfType, MethodDefinition OfObject)? Finds { get; }

    /// <summary>Gets the method that asks the runtime for each fact. Every reading takes a copy of it.</summary>
    public IReadOnlyDictionary<RuntimeFact, MethodDefinition> States { get; }

    /// <summary>Gets the method that takes each kind of value the parser tricks offer.</summary>
    public IReadOnlyDictionary<OfferKind, MethodDefinition> Offers { get; }

    /// <summary>Gets the method that looks for each sign of interference.</summary>
    public IReadOnlyDictionary<ProcessWatch, MethodDefinition> Watches { get; }

    /// <summary>Gets the method that waits to hear the length of compiled code.</summary>
    public MethodDefinition? Hears { get; }

    /// <summary>Gets the methods that look at the compiled code before and after the program rests.</summary>
    public (MethodDefinition Before, MethodDefinition After)? Rests { get; }

    /// <summary>Gets the method that reads the assembly in each way.</summary>
    public IReadOnlyDictionary<ImageWay, MethodDefinition> ImageWays { get; }

    public ClonedHeap? Heap { get; }

    /// <summary>Clones what the given algorithms need and writes a callee for each.</summary>
    public static AlgorithmClones CloneInto(
        ModuleDefinition module,
        TypeDefinition holder,
        string injectedNamespace,
        IReadOnlyCollection<string> algorithms,
        int workFactor,
        ulong naming,
        NameGenerator generator,
        InstrumentationResponse instrumentation,
        bool heap,
        bool reads,
        BoundSystem system,
        IReadOnlyList<ProcessWatch> watches)
    {
        if (workFactor < 1)
            throw new ArgumentOutOfRangeException(
                nameof(workFactor), workFactor, "A derivation runs at least one round.");

        var strict = system is not BoundSystem.None;
        List<string> requested = [];
        foreach (var hostCall in AlgorithmPrimitives.Every)
            if (algorithms.Contains(hostCall.Name, StringComparer.Ordinal))
                requested.Add(hostCall.Name);

        foreach (var algorithm in algorithms) AlgorithmPrimitives.Shaped(algorithm);

        var runtime = RuntimeSource.OpenRuntimeAssembly();
        var needed = Needed(requested, instrumentation, heap, reads, strict, watches);
        var cloner = new MemberCloner(module, new InjectTypeClonerListener(module));
        foreach (var name in needed) cloner.Include(Named(runtime, name));

        var cloned = cloner.Clone();
        List<TypeDefinition> landed = [];
        foreach (var type in cloned.ClonedTopLevelTypes)
        {
            type.Namespace = injectedNamespace;
            landed.Add(type);
        }

        if (strict) SystemBranches.Settle(landed, system is BoundSystem.Windows);

        // Nothing reflects over a clone and its property, event and parameter rows only give away names. A property row
        // also makes a compile over this artifact take the host to reach its accessors.
        RuntimeMetadataStripper.Strip(landed);
        RuntimeMessageStripper.Strip(landed);
        NativeStrings.Encrypt(module, landed, naming);

        var unmasks = instrumentation == InstrumentationResponse.Silent
            ? Cloned(runtime, cloned, Asking, "Unmask", 2)
            : null;
        var refuses = instrumentation == InstrumentationResponse.Loud
            ? Cloned(runtime, cloned, Asking, "ThrowIfInstrumented", 0)
            : null;

        var digest = Wants(requested, AlgorithmPrimitives.KeyedDigest)
            ? Cloned(runtime, cloned, Digesting, "Digest", 1)
            : null;

        var derive = Wants(requested, AlgorithmPrimitives.DerivedKey)
            ? Cloned(runtime, cloned, Deriving, "Derive", 3)
            : null;

        var expand = Wants(requested, AlgorithmPrimitives.DerivedKey) || Wants(requested, AlgorithmPrimitives.KeyedMask)
            ? Cloned(runtime, cloned, Deriving, "Expand", 3)
            : null;

        var collected = heap ? Collected(runtime, cloned) : null;
        var states = reads
            ? Enum.GetValues<RuntimeFact>().ToDictionary(
                fact => fact, fact => (MethodDefinition)cloned.GetClonedMember(
                    Named(runtime, Stating).Methods.Single(method => method.Name == fact.ToString())))
            : [];
        var offers = reads
            ? Enum.GetValues<OfferKind>().ToDictionary(
                kind => kind, kind => (MethodDefinition)cloned.GetClonedMember(
                    Named(runtime, Stating).Methods.Single(method => method.Name == kind.ToString())))
            : [];

        // A strict build runs on x64 only. It does not ask for the processor because a hook could answer that.
        var opens = strict ? nameof(RuntimeWatch.Opened) : nameof(RuntimeWatch.OpenedOnX64);
        var watched = watches.ToDictionary(
            watch => watch, watch => (MethodDefinition)cloned.GetClonedMember(
                Named(runtime, HolderOf(watch)).Methods.Single(
                    method => method.Name == (watch is ProcessWatch.Opened ? opens : watch.ToString()))));
        var finds = strict
            ? (Cloned(runtime, cloned, Finding, "OfType", 3), Cloned(runtime, cloned, Finding, "OfObject", 3))
            : ((MethodDefinition, MethodDefinition)?)null;
        var hears = strict ? Cloned(runtime, cloned, Hearing, "Of", 1) : null;
        var rests = watches.Contains(ProcessWatch.Compiler)
            ? (Cloned(runtime, cloned, Remembering, nameof(WrittenCode.Rest), 0),
                Cloned(runtime, cloned, Remembering, nameof(WrittenCode.Resume), 0))
            : ((MethodDefinition, MethodDefinition)?)null;
        var ways = strict
            ? Enum.GetValues<ImageWay>().ToDictionary(
                way => way, way => (MethodDefinition)cloned.GetClonedMember(
                    Named(runtime, Reading).Methods.Single(method => method.Name == way.ToString())))
            : [];

        // This must run after every member is resolved and before anything reads the module again. A kept algorithm
        // with its own name would stand out among the chosen names.
        RenameAll(landed, naming, generator);
        NarrowAll(landed);

        return new AlgorithmClones(
            requested, landed, holder, workFactor, digest, derive, expand, unmasks, refuses, states, finds,
            hears, rests, ways, watched, offers, collected);
    }

    public void Prune()
    {
        var module = _holder.DeclaringModule
            ?? throw new EmissionException("This clone's holder belongs to no module.");

        List<MethodDefinition> reached = [];
        if (Unmasks is not null) reached.Add(Unmasks);
        if (Refuses is not null) reached.Add(Refuses);

        // The program's entry calls it and is written later.
        if (Watches.TryGetValue(ProcessWatch.Breakpoints, out var takes)) reached.Add(takes);
        if (Hears is not null)
        {
            // The runtime calls the overrides. No instruction refers to them.
            reached.Add(Hears);
            reached.AddRange(Hears.DeclaringType!.Methods.Where(method => method.IsVirtual));
        }

        Landed = CloneSweep.Prune(module, Landed, reached);
        RefuseLeftBehind(Landed);
    }

    public IReadOnlyDictionary<string, IMethodDescriptor> SupplyTo(IlTarget target)
    {
        if (target.Holder != _holder)
            throw new EmissionException("This clone landed beside another target's holder.");

        var module = _holder.DeclaringModule
            ?? throw new EmissionException("This clone's holder belongs to no module.");

        Dictionary<string, IMethodDescriptor> supplied = new(StringComparer.Ordinal);
        foreach (var algorithm in Requested)
        {
            var callee = algorithm switch
            {
                AlgorithmPrimitives.KeyedDigest => Digests(target, module, Require(_digest, algorithm)),
                AlgorithmPrimitives.DerivedKey => Derives(
                    target, module, Require(_derive, algorithm), Require(_expand, algorithm), _workFactor),
                AlgorithmPrimitives.KeyedMask => Masks(target, module, Require(_expand, algorithm)),
                _ => throw new EmissionException($"No written primitive an artifact keeps is called '{algorithm}'.")
            };

            target.Supply(algorithm, callee);
            supplied[algorithm] = callee;
        }

        return supplied;
    }

    // A program does not ship with this compiler's runtime. A call into it would fail at run time and a look or a
    // reading takes any failure for a changed file.
    private static void RefuseLeftBehind(IReadOnlyList<TypeDefinition> landed)
    {
        var own = typeof(RuntimeWatch).Assembly.GetName().Name;
        foreach (var method in landed.SelfAndNested().SelectMany(type => type.Methods))
        foreach (var instruction in method.CilMethodBody?.Instructions ?? Enumerable.Empty<CilInstruction>())
        {
            var member = instruction.Operand as IMemberDescriptor;
            var named = instruction.Operand as ITypeDefOrRef ?? member?.DeclaringType;
            if (named?.Scope?.GetAssembly()?.Name == own)
                throw new EmissionException($"A kept method calls {instruction.Operand} that was not cloned.");
        }
    }

    private static string HolderOf(ProcessWatch watch)
    {
        return watch switch
        {
            ProcessWatch.Compiler => WatchingCompiler,
            ProcessWatch.Breakpoints => Breaking,
            _ => Watching
        };
    }

    private static IReadOnlyList<string> Needed(
        IReadOnlyCollection<string> algorithms, InstrumentationResponse instrumentation, bool heap, bool reads,
        bool strict, IReadOnlyList<ProcessWatch> watches)
    {
        List<string> needed = [];
        foreach (var algorithm in algorithms)
        {
            if (algorithm is AlgorithmPrimitives.KeyedDigest or AlgorithmPrimitives.DerivedKey or AlgorithmPrimitives.KeyedMask)
            {
                Admit(needed, Digesting);
                if (algorithm is not AlgorithmPrimitives.KeyedDigest) Admit(needed, Deriving);

                continue;
            }

            throw new EmissionException($"No written primitive an artifact keeps is called '{algorithm}'.");
        }

        if (needed.Count > 0) needed.Add(Tables);

        if (instrumentation is InstrumentationResponse.Loud or InstrumentationResponse.Silent) Admit(needed, Asking);

        if (reads) Admit(needed, Stating);
        if (watches.Count > 0)
        {
            Admit(needed, Watching);
            Admit(needed, Decoding);
            Admit(needed, Mapping);
            Admit(needed, Peeking);
            Admit(needed, Telling);
            Admit(needed, Calling);
        }

        if (watches.Contains(ProcessWatch.Compiler))
        {
            Admit(needed, WatchingCompiler);
            Admit(needed, Opening);
            Admit(needed, Inspecting);
            Admit(needed, Paging);
            Admit(needed, Allotting);
            Admit(needed, Remembering);
            Admit(needed, Seeing);
            Admit(needed, Guarding);
            Admit(needed, Sharing);
        }

        if (watches.Contains(ProcessWatch.Breakpoints)) Admit(needed, Breaking);

        if (strict)
        {
            Admit(needed, Finding);
            Admit(needed, Hearing);
            Admit(needed, Reading);
            Admit(needed, Mapping);
            Admit(needed, Peeking);
            Admit(needed, Telling);
            Admit(needed, Calling);
        }

        if (heap)
        {
            Admit(needed, Collecting);
            Admit(needed, Current);
        }

        return needed;
    }

    private static bool Wants(IReadOnlyList<string> requested, string algorithm)
    {
        return requested.Contains(algorithm, StringComparer.Ordinal);
    }

    private static ClonedHeap Collected(ModuleDefinition runtime, MemberCloneResult cloned)
    {
        return new ClonedHeap
        {
            Heap = (TypeDefinition)cloned.GetClonedMember(Named(runtime, Collecting)),
            Current = (TypeDefinition)cloned.GetClonedMember(Named(runtime, Current)),
            Opens = Cloned(runtime, cloned, Collecting, ".ctor", 2),
            Enters = Cloned(runtime, cloned, Collecting, "Enter", 1),
            Leaves = Cloned(runtime, cloned, Collecting, "Leave", 0),
            Takes = Cloned(runtime, cloned, Collecting, "Take", 1),
            Limit = Cloned(runtime, cloned, Collecting, "get_Limit", 0),
            Opening = Cloned(runtime, cloned, Collecting, "BeginCollection", 1),
            Reaches = Cloned(runtime, cloned, Collecting, "MarkWord", 1),
            Next = Cloned(runtime, cloned, Collecting, "Next", 0),
            Sweeps = Cloned(runtime, cloned, Collecting, "Sweep", 0),
            NextCleared = Cloned(runtime, cloned, Collecting, "NextCleared", 0),
            LayFrom = Cloned(runtime, cloned, Collecting, "UnwrittenFrom", 0),
            LayTo = Cloned(runtime, cloned, Collecting, "UnwrittenTo", 0),
            Retain = Cloned(runtime, cloned, Collecting, "Keep", 1),
            Claims = Cloned(runtime, cloned, Collecting, "RegisterState", 1),
            Releases = Cloned(runtime, cloned, Collecting, "RemoveState", 1),
            StateCount = Cloned(runtime, cloned, Collecting, "get_StateCount", 0),
            FakeFrameAt = Cloned(runtime, cloned, Collecting, "StateAt", 1),
            Block = Cloned(runtime, cloned, Current, "get_Block", 0),
            Parks = Cloned(runtime, cloned, Current, "Park", 0),
            Unparks = Cloned(runtime, cloned, Current, "Unpark", 0),
            Roots = Cloned(runtime, cloned, Collecting, "MarkRoot", 1)
        };
    }

    private static MethodDefinition Require(MethodDefinition? member, string algorithm)
    {
        return member
               ?? throw new EmissionException(
                   $"This clone has no written member for the callee of '{algorithm}'.");
    }

    private static void RenameAll(IReadOnlyList<TypeDefinition> landed, ulong naming, NameGenerator generator)
    {
        var words = new WordStream(naming, Naming);
        HashSet<string> taken = new(StringComparer.Ordinal);
        foreach (var type in landed) Rename(type, words, taken, generator);
    }

    private static void Rename(TypeDefinition type, WordStream words, ISet<string> taken, NameGenerator generator)
    {
        type.Name = NextName(words, taken, generator);

        foreach (var field in type.Fields) field.Name = NextName(words, taken, generator);

        foreach (var method in type.Methods)
        {
            if (method.Name?.ToString() is { } named && named.StartsWith('.')) continue;

            // An override or interface method is found by its name unless the type says which method it is.
            if (method.IsVirtual && type.MethodImplementations.All(bound => bound.Body != method)) continue;

            method.Name = NextName(words, taken, generator);
        }

        foreach (var nested in type.NestedTypes) Rename(nested, words, taken, generator);
    }

    private static void NarrowAll(IReadOnlyList<TypeDefinition> landed)
    {
        foreach (var type in landed)
        {
            type.Attributes &= ~TypeAttributes.VisibilityMask;
            Narrow(type);
        }
    }

    private static void Narrow(TypeDefinition type)
    {
        foreach (var field in type.Fields)
            field.Attributes = (field.Attributes & ~FieldAttributes.FieldAccessMask) | FieldAttributes.Assembly;

        foreach (var method in type.Methods)
        {
            if (method.IsVirtual) continue;

            method.Attributes = (method.Attributes & ~MethodAttributes.MemberAccessMask)
                                | MethodAttributes.Assembly;
        }

        foreach (var nested in type.NestedTypes) Narrow(nested);
    }

    private static string NextName(WordStream words, ISet<string> taken, NameGenerator generator)
    {
        while (true)
        {
            var name = generator.Of(words.Next());
            if (taken.Add(name)) return name;
        }
    }

    private static void Admit(List<string> needed, string type)
    {
        if (!Admitted.Contains(type, StringComparer.Ordinal) && !string.Equals(type, Tables, StringComparison.Ordinal))
            throw new EmissionException(
                $"'{type}' is not an algorithm that is the same whatever form this engine takes and no artifact can "
                + "contain the written one.");

        if (!needed.Contains(type, StringComparer.Ordinal)) needed.Add(type);
    }

    private static TypeDefinition Named(ModuleDefinition runtime, string name)
    {
        foreach (var type in RuntimeSource.Keepable(runtime))
            if (string.Equals(type.Name?.ToString(), name, StringComparison.Ordinal))
                return type;

        throw new EmissionException(
            $"The runtime this compiler ships contains no {name} and an artifact has no algorithm to keep.");
    }

    private static MethodDefinition Cloned(
        ModuleDefinition runtime, MemberCloneResult cloned, string type, string member, int takes)
    {
        foreach (var candidate in Named(runtime, type).Methods)
            if (string.Equals(candidate.Name?.ToString(), member, StringComparison.Ordinal)
                && candidate.Parameters.Count == takes)
                return (MethodDefinition)cloned.GetClonedMember(candidate);

        throw new EmissionException(
            $"The kept {type} has no {member} taking {takes} values and cannot be called.");
    }

    /// <summary>Returns the value the kept digest's callee returns for one run of bytes and one ordinal.</summary>
    public static ulong Digested(IReadOnlyList<byte> material, long ordinal)
    {
        return BitConverter.ToUInt64(
            Blake2s.Digest([.. material]), (int)(unchecked((ulong)ordinal) % (ulong)Words) * Places);
    }

    private static MethodDefinition Digests(
        IlTarget target,
        ModuleDefinition module,
        MethodDefinition digest)
    {
        var method = Declared(target, module);
        var body = method.CilMethodBody!;
        var code = body.Instructions;

        code.Add(CilOpCodes.Ldarg_0);
        code.Add(CilOpCodes.Call, Run(module));
        code.Add(CilOpCodes.Call, digest);
        Ordinal(code);
        RunWriting.ReadWord(body, module);
        code.Add(CilOpCodes.Ret);

        return method;
    }

    private static MethodDefinition Derives(
        IlTarget target,
        ModuleDefinition module,
        MethodDefinition derive,
        MethodDefinition expand,
        int workFactor)
    {
        var method = Declared(target, module);
        var body = method.CilMethodBody!;
        var code = body.Instructions;

        var derived = new CilLocalVariable(Bytes(module));
        var key = new CilLocalVariable(Bytes(module));
        body.LocalVariables.Add(derived);
        body.LocalVariables.Add(key);

        code.Add(CilOpCodes.Ldarg_0);
        code.Add(CilOpCodes.Call, Run(module));
        code.Add(CilOpCodes.Ldc_I4_0);
        code.Add(CilOpCodes.Newarr, module.CorLibTypeFactory.Byte.ToTypeDefOrRef());
        code.Add(CilOpCodes.Ldc_I4, workFactor);
        code.Add(CilOpCodes.Call, derive);
        code.Add(CilOpCodes.Stloc, derived);
        code.Add(CilOpCodes.Ldloc, derived);
        code.Add(CilOpCodes.Ldarg_1);
        RunWriting.WriteWord(body, module);
        code.Add(CilOpCodes.Ldc_I4, Places);
        code.Add(CilOpCodes.Call, expand);
        code.Add(CilOpCodes.Stloc, key);
        code.Add(CilOpCodes.Ldloc, key);
        code.Add(CilOpCodes.Ldc_I4_0);
        RunWriting.ReadWord(body, module);
        RunWriting.Clear(body, module, derived);
        RunWriting.Clear(body, module, key);
        code.Add(CilOpCodes.Ret);

        return method;
    }

    private static MethodDefinition Masks(IlTarget target, ModuleDefinition module, MethodDefinition expand)
    {
        var method = Declared(target, module);
        var body = method.CilMethodBody!;
        var code = body.Instructions;

        var part = new CilLocalVariable(Bytes(module));
        var length = new CilLocalVariable(module.CorLibTypeFactory.Int32);
        var stream = new CilLocalVariable(Bytes(module));
        var at = new CilLocalVariable(module.CorLibTypeFactory.Int32);
        var key = new CilLocalVariable(Bytes(module));
        foreach (var local in new[] { part, length, stream, at, key }) body.LocalVariables.Add(local);

        code.Add(CilOpCodes.Ldarg_0);
        code.Add(CilOpCodes.Call, Run(module));
        code.Add(CilOpCodes.Stloc, part);
        code.Add(CilOpCodes.Ldloc, part);
        code.Add(CilOpCodes.Ldlen);
        code.Add(CilOpCodes.Conv_I4);
        code.Add(CilOpCodes.Stloc, length);

        var masks = new CilInstruction(CilOpCodes.Ldarg_1);
        code.Add(CilOpCodes.Ldloc, length);
        code.Add(CilOpCodes.Brtrue, new CilInstructionLabel(masks));
        code.Add(CilOpCodes.Ldc_I4_0);
        code.Add(CilOpCodes.Conv_U8);
        code.Add(CilOpCodes.Ret);

        code.Add(masks);
        RunWriting.WriteWord(body, module);
        code.Add(CilOpCodes.Stloc, key);
        code.Add(CilOpCodes.Ldloc, key);
        code.Add(CilOpCodes.Ldc_I4_0);
        code.Add(CilOpCodes.Newarr, module.CorLibTypeFactory.Byte.ToTypeDefOrRef());
        code.Add(CilOpCodes.Ldloc, length);
        code.Add(CilOpCodes.Call, expand);
        code.Add(CilOpCodes.Stloc, stream);
        RunWriting.Clear(body, module, key);
        code.Add(CilOpCodes.Ldc_I4_0);
        code.Add(CilOpCodes.Stloc, at);

        var tested = new CilInstruction(CilOpCodes.Ldloc, at);
        var loadResult = new CilInstruction(CilOpCodes.Ldloc, length);
        code.Add(tested);
        code.Add(CilOpCodes.Ldloc, length);
        code.Add(CilOpCodes.Bge, new CilInstructionLabel(loadResult));

        code.Add(CilOpCodes.Ldloc, part);
        code.Add(CilOpCodes.Ldloc, at);
        code.Add(CilOpCodes.Ldloc, part);
        code.Add(CilOpCodes.Ldloc, at);
        code.Add(CilOpCodes.Ldelem_U1);
        code.Add(CilOpCodes.Ldloc, stream);
        code.Add(CilOpCodes.Ldloc, at);
        code.Add(CilOpCodes.Ldelem_U1);
        code.Add(CilOpCodes.Sub);
        code.Add(CilOpCodes.Conv_U1);
        code.Add(CilOpCodes.Stelem_I1);

        code.Add(CilOpCodes.Ldloc, at);
        code.Add(CilOpCodes.Ldc_I4_1);
        code.Add(CilOpCodes.Add);
        code.Add(CilOpCodes.Stloc, at);
        code.Add(CilOpCodes.Br, new CilInstructionLabel(tested));

        code.Add(loadResult);
        code.Add(CilOpCodes.Conv_U8);
        code.Add(CilOpCodes.Ret);

        return method;
    }

    private static void Ordinal(CilInstructionCollection code)
    {
        code.Add(CilOpCodes.Ldarg_1);
        code.Add(CilOpCodes.Ldc_I8, Words);
        code.Add(CilOpCodes.Rem_Un);
        code.Add(CilOpCodes.Conv_I4);
        code.Add(CilOpCodes.Ldc_I4, Places);
        code.Add(CilOpCodes.Mul);
    }

    private static MethodDefinition Declared(IlTarget target, ModuleDefinition module)
    {
        var method = new MethodDefinition(
            target.NextName(),
            EngineAccess.Member,
            MethodSignature.CreateStatic(
                module.CorLibTypeFactory.UInt64,
                [module.CorLibTypeFactory.Object, module.CorLibTypeFactory.UInt64]));

        target.Holder.Methods.Add(method);
        method.CilMethodBody = new CilMethodBody { InitializeLocals = true };

        return method;
    }

    private static TypeSignature Bytes(ModuleDefinition module)
    {
        return module.CorLibTypeFactory.Byte.MakeSzArrayType();
    }

    private static IMethodDescriptor Run(ModuleDefinition module)
    {
        return ReferenceAs.Of(module, Bytes(module));
    }
}
