using System.Buffers.Binary;
using System.Globalization;
using AsmResolver;
using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Compile.Injection;
using CyutieVM.Core.Compile.Injection.Extensions;
using CyutieVM.Core.Compile.Shaping.Engine;
using CyutieVM.Core.Front.Analysis;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Front.Generics;

namespace CyutieVM.Core.Front.AntiDebug;

/// <summary>Adds the anti-debug readers to a program and makes chosen literals depend on them.</summary>
internal sealed class AntiDebugInjection
{
    /// <summary>
    ///     The size of the integrity table in bytes. It contains a count, the expected value, fourteen pairs of values,
    ///     its own file offset and a marker.
    /// </summary>
    public const int TableBytes = 256;

    public const int MarkerAt = TableBytes - 8;

    /// <summary>The offset in the integrity table of the table's own file offset.</summary>
    public const int PlacedAt = MarkerAt - 8;

    private const int Smallest = 8;

    private AntiDebugInjection(TypeDefinition routine, TypeDefinition host)
    {
        Routine = routine;
        Host = host;
    }

    /// <summary>
    ///     Gets the type the anti-debug routine is cloned into. The engine lifts it with the program's methods.
    /// </summary>
    public TypeDefinition Routine { get; }

    /// <summary>
    ///     Gets the type the services are cloned into. It stays CLR code until the last compile removes it.
    /// </summary>
    public TypeDefinition Host { get; }

    public AntiDebugReaders Readers { get; private set; }

    public int Sites { get; private set; }

    /// <summary>Gets how many numbers are wrong for a few inputs only while somebody watches.</summary>
    public int Traps { get; private set; }

    /// <summary>Gets how many literals reach only data.</summary>
    public int Eligible { get; private set; }

    public IReadOnlyList<string> Notes { get; private set; } = [];

    /// <summary>Determines whether the program has a number that reaches only data.</summary>
    public static bool HasNumbers(
        ModuleDefinition module, MethodDefinition entry, IReadOnlySet<MethodDefinition>? selected, bool isLibrary)
    {
        HashSet<MethodDefinition> skipped =
        [
            .. ProgramMethods(module).Where(method =>
                HostPointers.Refusal(method) is not null
                || (selected is not null && !selected.Contains(method) && !ReferenceEquals(method, entry)))
        ];

        return DataOnlyLiterals.Of(module, skipped, isLibrary ? null : entry, isLibrary).Eligible.Count > 0;
    }

    public static AntiDebugInjection Apply(
        ModuleDefinition module, KeySchedule keys, AntiDebugLevel level, AntiDebugReaders readers, MethodDefinition entry,
        IReadOnlySet<MethodDefinition>? selected, bool isLibrary, string? keyed, bool trapping)
    {
        if (level == AntiDebugLevel.Off) throw new ArgumentOutOfRangeException(nameof(level), level, "AntiDebug is off.");

        List<string> notes = [];
        if ((readers & AntiDebugReaders.Tracer) != 0 && ListensToEvents(module))
        {
            readers &= ~AntiDebugReaders.Tracer;
            notes.Add("tracer left out: the program creates its own event listener and that listener could enable the "
                      + "runtime's events");
        }

        var all = ProgramMethods(module);
        var keyedMethod = keyed is null ? null : KeyedMethod(all, keyed);

        // Only virtualized methods may call readers because CLR code cannot read the private words of the routine.
        List<MethodDefinition> outside = selected is null
            ? []
            : [.. all.Where(method => !selected.Contains(method) && !ReferenceEquals(method, entry))];
        List<MethodDefinition> program = [.. all.Except(outside)];
        if (keyedMethod is not null)
        {
            program.Remove(keyedMethod);
            foreach (var method in outside)
                if (method != keyedMethod
                    && method.CilMethodBody!.Instructions.Any(instruction => ReferenceEquals(instruction.Operand, keyedMethod)))
                    notes.Add($"{method.FullName} calls the keyed method and is not selected. Its calls return the "
                              + "value in every run");
        }

        var clones = TemplateCloner.Clone(module, [typeof(AntiDebugRoutine), typeof(AntiDebugServices)]);
        var routine = clones[0];
        var host = clones[1];

        Write(Method(routine, "Readers"), body => Constant(body, (int)readers));

        // The order matches the routine's fold. The two inverted switches come last in the second group.
        var probing = BinaryPrimitives.ReadInt64LittleEndian(keys.Subkey("anti-debug/probing/v1", 8));
        Write(Method(routine, "Probing"), body => Constant(body, probing));
        var probed = Probed.Select(name => name.ToUpperInvariant()).ToArray();
        Write(Method(routine, "Probe"), body => Digests(body, probed, probing));

        // Allowed assemblies are listed by name because callers can write to the artifact's folder. With an empty list
        // the routine trusts that folder instead.
        var allowed = ExpectedAssemblies.Of(module) ?? [];
        Write(Method(routine, "Allowance"), body => Constant(body, allowed.Count));
        Write(Method(routine, "Allowed"), body => Digests(body, allowed, probing));
        Write(Method(routine, "Spacing"), body => Constant(body, level == AntiDebugLevel.Heavy ? 16L : 0L));
        var odd = BinaryPrimitives.ReadInt64LittleEndian(keys.Subkey("anti-debug/odd/v1", 8)) | 1L;
        Write(Method(routine, "Odd"), body => Constant(body, odd));
        Write(Method(routine, "Executable"), body => Constant(body, isLibrary ? 0 : 1));

        // The scan looks for a return address inside the member that calls it and needs the address of that member.
        // This is written before any service is sized. Later shaping passes do not rewrite these two members.
        if ((readers & AntiDebugReaders.Executor) != 0)
            Write(Method(host, nameof(AntiDebugServices.GetCompiledAddress)),
                body => Entry(body, Method(host, nameof(AntiDebugServices.MeasureScan))));

        if ((readers & AntiDebugReaders.Integrity) != 0)
        {
            var marker = BinaryPrimitives.ReadInt64LittleEndian(keys.Subkey("anti-debug/marker/v1", 8)) | 1L;
            Write(Method(routine, "Marker"), body => Constant(body, marker));
            WriteTable(module, host, marker);
        }

        // Names such as path or process would describe the code. Calls pass arguments by position and need no names.
        RuntimeMetadataStripper.Strip([host]);

        // Strings are encrypted here because nothing rewrites a service afterwards.
        NativeStrings.Encrypt(
            module, [host], BinaryPrimitives.ReadUInt64LittleEndian(keys.Subkey("anti-debug/strings/v1", 8)));

        HashSet<MethodDefinition> kept = [];
        foreach (var type in new[] { host }.SelfAndNested())
        foreach (var method in type.Methods)
            if (method.CilMethodBody is not null)
                kept.Add(method);

        // This runs before the reader calls are added to keep their literals out.
        HashSet<MethodDefinition> skipped = [.. routine.Methods, .. kept, .. outside];
        foreach (var method in program)
            if (HostPointers.Refusal(method) is not null)
                skipped.Add(method);

        var literals = DataOnlyLiterals.Of(module, skipped, isLibrary ? null : entry, isLibrary).Eligible;

        var antiDebug = new AntiDebugInjection(routine, host) { Readers = readers, Eligible = literals.Count };
        var draw = new Random(BinaryPrimitives.ReadInt32LittleEndian(keys.Subkey("anti-debug/draw/v1", 4)));

        // The services a reader calls contain native code that the static layout cannot see through. An initializer
        // that reaches a reader would leave every static without a cell.
        antiDebug.Sites = CallReaders(
            module, program, InitializerReach.Of(all), Method(routine, "Run"), entry, isLibrary, level, draw);
        FieldDefinition[] words =
        [
            Field(routine, "_first"), Field(routine, "_second"), Field(routine, "_third"), Field(routine, "_fourth")
        ];
        if (keyedMethod is not null)
        {
            Key(program, keyedMethod, words, keys, keyed!, notes);
        }
        else
        {
            MixLiterals(module, literals, words, Count(level, 4, 12, 32), draw);
            if (trapping)
                antiDebug.Traps = AntiDebugTraps.Set(
                    module, literals, RepeatedMethods.Of(program), [Field(routine, "_fifth"), Field(routine, "_sixth")],
                    Count(level, 2, 6, 16), draw);
        }

        // Without a trap a quiet reader would change nothing.
        var quiet = antiDebug.Traps > 0 ? readers & AntiDebugTraps.Quiet : AntiDebugReaders.None;
        Write(Method(routine, "Quiet"), body => Constant(body, (int)quiet));

        if (keyedMethod is null && antiDebug.Eligible == 0)
            notes.Add("no literal of the program reaches only data and an instrumented run has nothing to get wrong");

        antiDebug.Notes = notes;

        return antiDebug;
    }

    public static int Count(AntiDebugLevel level, int light, int normal, int heavy)
    {
        return level switch
        {
            AntiDebugLevel.Light => light,
            AntiDebugLevel.Normal => normal,
            AntiDebugLevel.Heavy => heavy,
            _ => 0
        };
    }

    public static FieldDefinition? TableOf(TypeDefinition host)
    {
        return host.Fields.FirstOrDefault(field => field.HasFieldRva
                                                   && field.FieldRva is DataSegment { Data.Length: TableBytes });
    }

    private static List<MethodDefinition> ProgramMethods(ModuleDefinition module)
    {
        return [.. module.GetAllTypes().SelectMany(type => type.Methods).Where(method => method.CilMethodBody is not null)];
    }

    private static int CallReaders(
        ModuleDefinition module, IReadOnlyList<MethodDefinition> program, IReadOnlySet<MethodDefinition> early,
        MethodDefinition run, MethodDefinition entry, bool isLibrary, AntiDebugLevel level, Random draw)
    {
        List<MethodDefinition> sites = isLibrary
            ? [.. program.Where(method => IsExported(method) && !method.IsConstructor && Plain(method))]
            : [entry];
        sites.RemoveAll(early.Contains);

        var cold = FindColdMethods(program).Where(method => !sites.Contains(method) && !early.Contains(method)).ToList();
        var extra = Count(level, 2, 6, 16);
        for (var taken = 0; taken < extra && cold.Count > 0; taken++)
        {
            var at = draw.Next(cold.Count);
            sites.Add(cold[at]);
            cold.RemoveAt(at);
        }

        foreach (var site in sites)
        {
            var salt = (long)((ulong)draw.NextInt64() | 1UL);
            var word = draw.Next(4);
            site.CilMethodBody!.Instructions.InsertRange(0,
            [
                new CilInstruction(CilOpCodes.Ldc_I4, word),
                new CilInstruction(CilOpCodes.Ldc_I8, salt),
                new CilInstruction(CilOpCodes.Call, module.DefaultImporter.ImportMethod(run))
            ]);
        }

        return sites.Count;
    }

    private static List<MethodDefinition> FindColdMethods(IReadOnlyList<MethodDefinition> program)
    {
        var repeated = RepeatedMethods.Of(program);

        return
        [
            .. program.Where(method => !repeated.Contains(method)
                                       && !method.IsConstructor
                                       && !method.IsVirtual
                                       && Plain(method)
                                       && HostPointers.Refusal(method) is null
                                       && method.CilMethodBody!.Instructions.Sum(instruction => instruction.Size) >= Smallest)
        ];
    }

    private static bool Plain(MethodDefinition method)
    {
        if (method.GenericParameters.Count > 0) return false;

        for (var type = method.DeclaringType; type is not null; type = type.DeclaringType)
            if (type.GenericParameters.Count > 0 || type.Name?.Value.Contains('<') == true)
                return false;

        return method.Name?.Value.Contains('<') != true;
    }

    private static void MixLiterals(
        ModuleDefinition module,
        IReadOnlyList<DataLiteral> literals,
        IReadOnlyList<FieldDefinition> words,
        int wanted,
        Random draw)
    {
        var pool = literals.ToList();
        var importer = module.DefaultImporter;
        var poisoned = 0;
        while (poisoned < wanted && pool.Count > 0)
        {
            var at = draw.Next(pool.Count);
            var (method, literal, _) = pool[at];
            pool.RemoveAt(at);

            var word = importer.ImportField(words[draw.Next(words.Count)]);
            var multiplier = (long)((ulong)draw.NextInt64() | 1UL);
            List<CilInstruction> antiDebug =
            [
                new(CilOpCodes.Ldsfld, word),
                new(CilOpCodes.Ldc_I8, multiplier),
                new(CilOpCodes.Mul)
            ];

            var floating = literal.OpCode.Code is CilCode.Ldc_R4 or CilCode.Ldc_R8;
            if (literal.OpCode.Code == CilCode.Ldc_R4) antiDebug.Add(new CilInstruction(CilOpCodes.Conv_R4));
            else if (literal.OpCode.Code == CilCode.Ldc_R8) antiDebug.Add(new CilInstruction(CilOpCodes.Conv_R8));
            else if (literal.OpCode.Code != CilCode.Ldc_I8) antiDebug.Add(new CilInstruction(CilOpCodes.Conv_I4));

            antiDebug.Add(new CilInstruction(floating
                ? CilOpCodes.Add
                : draw.Next(3) switch
                {
                    0 => CilOpCodes.Add,
                    1 => CilOpCodes.Sub,
                    _ => CilOpCodes.Xor
                }));

            var instructions = method.CilMethodBody!.Instructions;
            instructions.InsertRange(instructions.IndexOf(literal) + 1, antiDebug);
            poisoned++;
        }
    }

    private static MethodDefinition KeyedMethod(IReadOnlyList<MethodDefinition> program, string named)
    {
        var wanted = named.Replace(" ", "", StringComparison.Ordinal);
        var method = program.FirstOrDefault(candidate => candidate.FullName.Replace(" ", "", StringComparison.Ordinal) == wanted)
                     ?? throw new NotSupportedException(
                         $"'{named}' is named as the keyed method but the program declares no method of that name.");

        if (method is not { IsStatic: true, Signature: { } signature }
            || signature.ReturnType.ElementType != ElementType.U8
            || signature.ParameterTypes.Count != 1
            || signature.ParameterTypes[0].ElementType != ElementType.U8)
            throw new NotSupportedException(
                $"'{named}' is named as the keyed method but a keyed method must be static, take one unsigned 64 bit "
                + "word and return it.");

        return method;
    }

    private static void Key(
        IReadOnlyList<MethodDefinition> program,
        MethodDefinition keyed,
        IReadOnlyList<FieldDefinition> words,
        KeySchedule keys,
        string named,
        List<string> notes)
    {
        var mixing = keys.Subkey("anti-debug/keyed/v1", 24);
        var start = BinaryPrimitives.ReadInt64LittleEndian(mixing);
        var first = BinaryPrimitives.ReadInt64LittleEndian(mixing.AsSpan(8)) | 1L;
        var second = BinaryPrimitives.ReadInt64LittleEndian(mixing.AsSpan(16)) | 1L;
        var clean = Mix(0, start, first, second);
        var world = BinaryPrimitives.ReadInt64LittleEndian(keys.Subkey("anti-debug/world/v1", 8)) | 1L;
        var watched = Mix(world, start, first, second);

        var sites = 0;
        foreach (var method in program)
        {
            var body = method.CilMethodBody!;
            var instructions = body.Instructions;
            for (var at = 0; at < instructions.Count; at++)
            {
                var call = instructions[at];
                if (!ReferenceEquals(call.Operand, keyed)) continue;

                if (call.OpCode.Code != CilCode.Call)
                    throw new NotSupportedException(
                        $"'{named}' is named as the keyed method but {method.FullName} takes its address and that use "
                        + "cannot be keyed.");

                // A type initializer runs before the entry's reading pass. A site there would always read clean.
                if (method is { IsConstructor: true, IsStatic: true })
                    throw new NotSupportedException(
                        $"'{named}' is named as the keyed method but {method.FullName} calls it before the program's "
                        + "first reading. That call would always return the value.");

                List<CilInstruction> keying;
                if (at > 0 && instructions[at - 1] is { OpCode.Code: CilCode.Ldc_I8, Operand: long value }
                           && !IsTarget(body, instructions[at - 1]))
                {
                    instructions[at - 1].Operand = value ^ clean;
                    keying = [];
                    notes.Add(string.Create(CultureInfo.InvariantCulture,
                        $"keyed 0x{value:X16} produces 0x{value ^ clean ^ watched:X16} in a watched run"));
                }
                else
                {
                    keying = [new CilInstruction(CilOpCodes.Ldc_I8, clean), new CilInstruction(CilOpCodes.Xor)];
                }

                keying.AddRange(
                [
                    new CilInstruction(CilOpCodes.Ldsfld, words[0]),
                    new CilInstruction(CilOpCodes.Ldsfld, words[1]),
                    new CilInstruction(CilOpCodes.Xor),
                    new CilInstruction(CilOpCodes.Ldsfld, words[2]),
                    new CilInstruction(CilOpCodes.Xor),
                    new CilInstruction(CilOpCodes.Ldsfld, words[3]),
                    new CilInstruction(CilOpCodes.Xor),
                    new CilInstruction(CilOpCodes.Dup),
                    new CilInstruction(CilOpCodes.Neg),
                    new CilInstruction(CilOpCodes.Or),
                    new CilInstruction(CilOpCodes.Ldc_I4, 63),
                    new CilInstruction(CilOpCodes.Shr_Un),
                    new CilInstruction(CilOpCodes.Ldc_I8, world),
                    new CilInstruction(CilOpCodes.Mul),
                    new CilInstruction(CilOpCodes.Ldc_I8, start),
                    new CilInstruction(CilOpCodes.Xor),
                    new CilInstruction(CilOpCodes.Ldc_I8, first),
                    new CilInstruction(CilOpCodes.Mul),
                    new CilInstruction(CilOpCodes.Dup),
                    new CilInstruction(CilOpCodes.Ldc_I4, 29),
                    new CilInstruction(CilOpCodes.Shr_Un),
                    new CilInstruction(CilOpCodes.Xor),
                    new CilInstruction(CilOpCodes.Ldc_I8, second),
                    new CilInstruction(CilOpCodes.Mul),
                    new CilInstruction(CilOpCodes.Dup),
                    new CilInstruction(CilOpCodes.Ldc_I4, 32),
                    new CilInstruction(CilOpCodes.Shr_Un),
                    new CilInstruction(CilOpCodes.Xor),
                    new CilInstruction(CilOpCodes.Xor)
                ]);

                call.OpCode = keying[0].OpCode;
                call.Operand = keying[0].Operand;
                instructions.InsertRange(at + 1, keying.Skip(1));
                at += keying.Count - 1;
                sites++;
            }
        }

        if (sites == 0)
            throw new NotSupportedException($"'{named}' is named as the keyed method but nothing in the program calls "
                + "it.");

        keyed.DeclaringType!.Methods.Remove(keyed);
    }

    private static long Mix(long word, long start, long first, long second)
    {
        var mixed = unchecked((word ^ start) * first);
        mixed ^= (long)((ulong)mixed >> 29);
        mixed = unchecked(mixed * second);

        return mixed ^ (long)((ulong)mixed >> 32);
    }

    private static bool IsTarget(CilMethodBody body, CilInstruction instruction)
    {
        body.Instructions.CalculateOffsets();
        var offset = instruction.Offset;

        return CilFlow.TargetSet(body.Instructions).Contains(offset)
               || body.ExceptionHandlers.Any(handler => handler.TryStart?.Offset == offset
                                                        || handler.HandlerStart?.Offset == offset
                                                        || handler.FilterStart?.Offset == offset);
    }

    private static void WriteTable(ModuleDefinition module, TypeDefinition host, long marker)
    {
        var layout = new TypeDefinition(null, "Table",
            TypeAttributes.NestedPrivate | TypeAttributes.Sealed | TypeAttributes.ExplicitLayout,
            module.DefaultImporter.ImportType(typeof(ValueType)))
        {
            ClassLayout = new ClassLayout(1, TableBytes)
        };
        host.NestedTypes.Add(layout);

        var bytes = new byte[TableBytes];
        BinaryPrimitives.WriteInt64LittleEndian(bytes.AsSpan(MarkerAt), marker);
        var table = new FieldDefinition("table", FieldAttributes.Private | FieldAttributes.Static,
            new FieldSignature(layout.ToTypeSignature()))
        {
            FieldRva = new DataSegment(bytes),
            HasFieldRva = true
        };
        host.Fields.Add(table);

        Write(Method(host, nameof(AntiDebugServices.GetTableAddress)), body =>
        {
            body.Instructions.Add(CilOpCodes.Ldsflda, table);
            body.Instructions.Add(CilOpCodes.Conv_U8);
            body.Instructions.Add(CilOpCodes.Ret);
        });
    }

    private static bool ListensToEvents(ModuleDefinition module)
    {
        foreach (var type in module.GetAllTypes())
        {
            for (var baseType = type.BaseType; baseType is not null;)
            {
                if (baseType.IsTypeOf("System.Diagnostics.Tracing", "EventListener")) return true;

                baseType = baseType.TryResolve(module.RuntimeContext, out var resolved) ? resolved.BaseType : null;
            }
        }

        return false;
    }

    private static bool IsExported(MethodDefinition method)
    {
        if (!method.IsPublic) return false;

        for (var type = method.DeclaringType; type is not null; type = type.DeclaringType)
            if (!(type.IsPublic || type.IsNestedPublic))
                return false;

        return true;
    }

    private static readonly string[] Probed =
    [
        "CORECLR_ENABLE_PROFILING", "CORECLR_ENABLE_PROFILING_32", "CORECLR_ENABLE_PROFILING_64",
        "COR_ENABLE_PROFILING", "DOTNET_EnableEventPipe", "COMPlus_EnableEventPipe",
        "DOTNET_DiagnosticPorts", "COMPlus_DiagnosticPorts", "DOTNET_ForceEnc", "COMPlus_ForceEnc",
        "DOTNET_EnableWriteXorExecute", "COMPlus_EnableWriteXorExecute",
        "DOTNET_STARTUP_HOOKS", "COMPlus_STARTUP_HOOKS", "CORECLR_PROFILER", "DOTNET_PROFILER",
        "DOTNET_AltJitName", "COMPlus_AltJitName",
        "DOTNET_JitStdOutFile", "COMPlus_JitStdOutFile", "DOTNET_JitDisasmSummary",
        "COMPlus_JitDisasmSummary", "DOTNET_JitDisasm", "DOTNET_AltJit"
    ];

    private static void Digests(CilMethodBody body, IReadOnlyList<string> named, long key)
    {
        if (named.Count == 0)
        {
            Constant(body, 0L);

            return;
        }

        var code = body.Instructions;
        var none = new CilInstruction(CilOpCodes.Ldc_I8, 0L);
        List<CilInstruction> cases =
            [.. named.Select(one => new CilInstruction(CilOpCodes.Ldc_I8, Digest(one, key)))];

        code.Add(CilOpCodes.Ldarg_0);
        code.Add(CilOpCodes.Switch, cases.Select(ICilLabel (one) => one.CreateLabel()).ToList());
        code.Add(none);
        code.Add(CilOpCodes.Ret);
        foreach (var load in cases)
        {
            code.Add(load);
            code.Add(CilOpCodes.Ret);
        }
    }

    private static long Digest(string name, long key)
    {
        var hash = (ulong)key;
        foreach (var letter in name) hash = unchecked((hash ^ (byte)letter) * AntiDebugServices.Parts.Prime);

        return unchecked((long)hash);
    }

    private static MethodDefinition Method(TypeDefinition type, string name)
    {
        return type.Methods.First(method => method.Name == name);
    }

    private static FieldDefinition Field(TypeDefinition type, string name)
    {
        return type.Fields.First(field => field.Name == name);
    }

    private static void Write(MethodDefinition method, Action<CilMethodBody> write)
    {
        var body = new CilMethodBody();
        write(body);
        method.CilMethodBody = body;
    }

    private static void Constant(CilMethodBody body, int value)
    {
        body.Instructions.Add(CilOpCodes.Ldc_I4, value);
        body.Instructions.Add(CilOpCodes.Ret);
    }

    private static void Constant(CilMethodBody body, long value)
    {
        body.Instructions.Add(CilOpCodes.Ldc_I8, value);
        body.Instructions.Add(CilOpCodes.Ret);
    }

    private static void Entry(CilMethodBody body, MethodDefinition method)
    {
        body.Instructions.Add(CilOpCodes.Ldftn, method);
        body.Instructions.Add(CilOpCodes.Conv_I8);
        body.Instructions.Add(CilOpCodes.Ret);
    }
}
