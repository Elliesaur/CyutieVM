using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Compile.Injection;
using CyutieVM.Core.Compile.Injection.Extensions;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Front.Rewriting;

namespace CyutieVM.Core.Front.Text;

/// <summary>Turns a program's strings into runs of characters to inspect them without host calls.</summary>
internal sealed partial class StringRunRewrite : IInputRewrite
{
    private const string TypeName = "Runs";

    private const string LiteralPrefix = "Spelt";

    private const int Filler = ' ';

    // Other assemblies call a library with strings.
    public bool IsEnabled(RewriteContext context)
    {
        return context.Options.StringRuns && !context.IsLibrary;
    }

    public void Apply(RewriteContext context)
    {
        context.Strings = Rewrite(context.Module, [], false, context.Options.NativeMethods);
    }

    private static StringRuns Rewrite(
        ModuleDefinition module,
        IReadOnlyList<TypeDefinition> injected,
        bool measures,
        IReadOnlySet<MethodDefinition> kept)
    {
        // The injected runtime, anti-debug services and other compiler code are not the program's even when lifted or
        // native.
        HashSet<TypeDefinition> ours = [.. injected.SelfAndNested()];
        var own = module.GetAllTypes()
            .Where(type => !ToolchainTypes.IsToolchainOwn(type) && !RuntimeSource.IsCloned(type)
                           && !ours.Contains(type))
            .ToList();

        // Types with a native body are left alone. Native code calling an owned routine would enter the engine from
        // inside the module and the engine refuses that.
        var rewriting = own.Where(type => type.Methods.All(method => !kept.Contains(method))).ToList();
        var entry = module.ManagedEntryPointMethod;
        // The rewrite is all or nothing because native methods keep strings while their callers would have runs. The
        // integrity reader measures the rewritten bodies.
        if (measures || RunsNative(own, rewriting) || HoldsStrings(rewriting, entry)) return StringRuns.Unchanged;

        var run = module.CorLibTypeFactory.Char.MakeSzArrayType();
        if (Survey(module, run, own, rewriting, entry) is not { } reading) return StringRuns.Unchanged;

        if (reading.Tabled.Count == 0 && reading.Shimmed.Count == 0 && !reading.Literals) return StringRuns.Unchanged;

        // A shim keeps its host call. Adapting pays off only if the sites turned into instructions outnumber the two
        // members the adapters call.
        var before = reading.Tabled.Keys.Concat(reading.Shimmed).Concat(reading.Others)
            .ToHashSet(StringComparer.Ordinal);
        if (Current(reading).Count >= before.Count) return StringRuns.Unchanged;

        var host = RoutineCloner.Add(module, TypeName, typeof(TextMarshal), Wanted(reading));
        var shims = new Shims(module, host);
        Dictionary<string, MethodDefinition> spelt = new(StringComparer.Ordinal);
        foreach (var method in rewriting.SelectMany(type => type.Methods))
        {
            if (!ReferenceEquals(method, entry)) Retype(method, run);
            if (method.CilMethodBody is not { } body) continue;

            foreach (var local in body.LocalVariables)
                if (IsStringLike(local.VariableType))
                    local.VariableType = Substituted(local.VariableType, run);

            body.Instructions.ExpandMacros();
            Rewrite(module, own, body, host, shims, spelt, run, reading.WidenedIn(body));
            body.Instructions.OptimizeMacros();
        }

        return new StringRuns { Routines = host };
    }

    private static bool RunsNative(IReadOnlyList<TypeDefinition> own, IReadOnlyList<TypeDefinition> rewriting)
    {
        var writing = rewriting.ToHashSet();
        return own.Any(type => !writing.Contains(type));
    }

    private static bool HoldsStrings(IReadOnlyList<TypeDefinition> own, MethodDefinition? entry)
    {
        foreach (var type in own)
        {
            foreach (var field in type.Fields)
            {
                // Nothing reads a literal field at run time because every site has the characters itself.
                if (field.IsLiteral) continue;
                // Nothing retypes a field. A run stored into a string field would leave the engine reading a slot of
                // the wrong kind.
                if (field.Signature is { } signature && IsStringLike(signature.FieldType))
                    return true;
            }

            foreach (var method in type.Methods)
            {
                if (ReferenceEquals(method, entry)) continue;
                if (method.Signature is { } signature
                    && (Nests(signature.ReturnType) || signature.ParameterTypes.Any(Nests)))
                    return true;

                if (method.CilMethodBody is not { } body) continue;

                foreach (var local in body.LocalVariables)
                    if (Nests(local.VariableType))
                        return true;
            }
        }

        return false;
    }

    private static Reading? Survey(
        ModuleDefinition module,
        TypeSignature run,
        IReadOnlyList<TypeDefinition> own,
        IReadOnlyList<TypeDefinition> rewriting,
        MethodDefinition? entry)
    {
        // The runtime passes the entry host strings that nothing converts.
        if (entry is not null && ReadsStringArgument(entry)) return null;

        Reading reading = new();
        foreach (var method in rewriting.SelectMany(type => type.Methods))
        {
            if (FillsHostSlot(method, own)) return null;
            if (method.CilMethodBody is not { } body) continue;

            foreach (var instruction in body.Instructions)
            {
                if (instruction.OpCode.Code == CilCode.Ldstr)
                {
                    reading.Literals = true;

                    continue;
                }

                if (instruction.Operand is ITypeDefOrRef written && !IsElementOpcode(instruction.OpCode)
                    && ReplaceStringType(module, written, run) is not null)
                    return null;

                if (HostCall(instruction, own) is not { } called) continue;

                var name = called.FullName;
                if (Named(called) is { } stands) reading.Tabled[name] = stands;
                else if (!PassesString(called)) reading.Others.Add(name);
                else if (Adaptable(called)) reading.Shimmed.Add(name);
                else return null;
            }

            if (Widened(body, own) is not { } widened) return null;
            if (widened.Count > 0) reading.Widened[body] = widened;
        }

        return reading;
    }

    private static bool ReadsStringArgument(MethodDefinition entry)
    {
        return entry.CilMethodBody is { } body
               && body.Instructions.Any(instruction =>
                   (instruction.IsLdarg() || instruction.OpCode.Code is CilCode.Ldarga or CilCode.Ldarga_S)
                   && IsStringLike(instruction.GetParameter(entry.Parameters).ParameterType));
    }

    private static HashSet<string> Current(Reading reading)
    {
        var current = reading.Others.Concat(reading.Shimmed).ToHashSet(StringComparer.Ordinal);
        foreach (var pair in reading.Tabled)
            switch (pair.Value)
            {
                case nameof(TextMarshal.ReadLine):
                    current.Add("System.String System.Console::ReadLine()");
                    current.Add("System.Int32 System.String::get_Length()");
                    current.Add("System.Char System.String::get_Chars(System.Int32)");

                    break;
                case "Write":
                case "WriteLine":
                    current.Add($"System.Void System.Console::{pair.Value}(System.Char[])");

                    break;
                default:
                    break;
            }

        // The constructor builds host strings from runs and shims read host strings back with ToCharArray.
        if (reading.Shimmed.Count > 0 || reading.Widens)
            current.Add("System.Void System.String::.ctor(System.Char[])");
        if (reading.Shimmed.Count > 0) current.Add("System.Char[] System.String::ToCharArray()");

        return current;
    }

    private static IReadOnlySet<string> Wanted(Reading reading)
    {
        var wanted = new HashSet<string>(StringComparer.Ordinal);
        if (reading.Widens) wanted.Add(nameof(TextMarshal.Text));
        foreach (var stands in reading.Tabled.Values)
            switch (stands)
            {
                case nameof(TextMarshal.TrimEnd):
                    // Truncate returns a run of the first characters of another.
                    wanted.Add(stands);
                    wanted.Add("Truncate");

                    break;
                case nameof(TextMarshal.ReadLine):
                case nameof(TextMarshal.PadRight):
                case nameof(TextMarshal.Copy):
                    wanted.Add(stands);

                    break;
                case nameof(TextMarshal.Spell):
                    wanted.Add(stands);
                    wanted.Add(nameof(TextMarshal.Copy));

                    break;
                default:
                    break;
            }

        if (reading.Shimmed.Count == 0) return wanted;

        // The ones taking sets call the single run ones and need no other framework member.
        wanted.Add(nameof(TextMarshal.Text));
        wanted.Add(nameof(TextMarshal.Run));
        wanted.Add(nameof(TextMarshal.Texts));
        wanted.Add(nameof(TextMarshal.Runs));

        return wanted;
    }

    private static IMethodDescriptor? HostCall(CilInstruction instruction, IReadOnlyList<TypeDefinition> own)
    {
        if (instruction.Operand is not IMethodDescriptor called) return null;
        if (instruction.Operand is MemberReference { IsField: true }) return null;
        if (called.DeclaringType is TypeDefinition declaring && own.Contains(declaring)) return null;

        return called;
    }

    private static bool PassesString(IMethodDescriptor called)
    {
        return called.Signature is { } signature
               && (IsStringLike(signature.ReturnType) || signature.ParameterTypes.Any(IsStringLike) || Received(called));
    }

    private static bool Received(IMethodDescriptor called)
    {
        return called.Signature is { HasThis: true } && called.DeclaringType?.IsTypeOf("System", "String") == true;
    }

    private static bool Adaptable(IMethodDescriptor called)
    {
        return called.Signature is { } signature
               && signature.ParameterTypes.Append(signature.ReturnType).All(one => !IsStringLike(one) || IsShaped(one));
    }

    private static bool IsShaped(TypeSignature type)
    {
        return IsString(type) || (type is SzArrayTypeSignature array && IsString(array.BaseType));
    }

    private static string? Named(IMethodDescriptor called)
    {
        if (called.DeclaringType is not { } holder) return null;

        var name = called.Name?.ToString();
        var takes = called.Signature?.ParameterTypes.Count ?? 0;
        // A string is a run here and copying its characters copies the run.
        if (holder.IsTypeOf("System", "String"))
            return (name, takes) switch
            {
                ("get_Length", 0) => nameof(CilCode.Ldlen),
                ("get_Chars", 1) => nameof(CilCode.Ldelem_U2),
                ("ToCharArray", 0) => nameof(TextMarshal.Copy),
                (".ctor", 1) when called.Signature!.ParameterTypes[0] is SzArrayTypeSignature
                {
                    BaseType.ElementType: ElementType.Char
                } => nameof(TextMarshal.Spell),
                ("TrimEnd", 1) when IsMarked(called) => nameof(TextMarshal.TrimEnd),
                ("PadRight", 1) => nameof(TextMarshal.PadRight),
                _ => null
            };

        if (!holder.IsTypeOf("System", "Console")) return null;

        return (name, takes) switch
        {
            ("ReadLine", 0) => nameof(TextMarshal.ReadLine),
            ("Write", 1) when Stringed(called) => "Write",
            ("WriteLine", 1) when Stringed(called) => "WriteLine",
            _ => null
        };
    }

    private static bool IsMarked(IMethodDescriptor called)
    {
        return called.Signature is { } signature
               && signature.ParameterTypes[0] is SzArrayTypeSignature { BaseType: CorLibTypeSignature
               {
                   ElementType: ElementType.Char
               } };
    }

    private static bool Stringed(IMethodDescriptor called)
    {
        return called.Signature is { } signature && IsString(signature.ParameterTypes[0]);
    }

    private static void Retype(MethodDefinition method, TypeSignature run)
    {
        if (method.Signature is not { } signature) return;

        var moved = false;
        if (IsStringLike(signature.ReturnType))
        {
            signature.ReturnType = Substituted(signature.ReturnType, run);
            moved = true;
        }

        for (var at = 0; at < signature.ParameterTypes.Count; at++)
        {
            if (!IsStringLike(signature.ParameterTypes[at])) continue;

            signature.ParameterTypes[at] = Substituted(signature.ParameterTypes[at], run);
            moved = true;
        }

        if (moved) method.Parameters.PullUpdatesFromMethodSignature();
    }

    private static void Rewrite(
        ModuleDefinition module,
        IReadOnlyList<TypeDefinition> own,
        CilMethodBody body,
        TypeDefinition host,
        Shims shims,
        Dictionary<string, MethodDefinition> spelt,
        TypeSignature run,
        IReadOnlySet<CilInstruction> widened)
    {
        for (var at = 0; at < body.Instructions.Count; at++)
        {
            var instruction = body.Instructions[at];
            if (instruction.OpCode.Code == CilCode.Ldstr)
            {
                if (!widened.Contains(instruction))
                    Calls(instruction, GetEncoder(module, host, spelt, (string)instruction.Operand!));

                continue;
            }

            if (IsElementOpcode(instruction.OpCode) && instruction.Operand is ITypeDefOrRef written
                && ReplaceStringType(module, written, run) is { } restanding)
            {
                instruction.Operand = restanding;

                continue;
            }

            if (HostCall(instruction, own) is not { } called) continue;
            if (Named(called) is not { } stands)
            {
                if (!PassesString(called)) continue;

                Calls(instruction, shims.For(called, instruction.OpCode));

                continue;
            }

            switch (stands)
            {
                case nameof(CilCode.Ldlen):
                    instruction.OpCode = CilOpCodes.Ldlen;
                    instruction.Operand = null;
                    body.Instructions.Insert(at + 1, new CilInstruction(CilOpCodes.Conv_I4));
                    at++;

                    break;
                case nameof(CilCode.Ldelem_U2):
                    instruction.OpCode = CilOpCodes.Ldelem_U2;
                    instruction.Operand = null;

                    break;
                case nameof(TextMarshal.PadRight):
                    body.Instructions.Insert(at, new CilInstruction(CilOpCodes.Ldc_I4, Filler));
                    at++;
                    Calls(body.Instructions[at], RoutineCloner.FindMethod(host, stands));

                    break;
                case "Write":
                case "WriteLine":
                    instruction.Operand = Writing(module, called, stands, run);

                    break;
                default:
                    Calls(instruction, RoutineCloner.FindMethod(host, stands));

                    break;
            }
        }

        // Conversions go in last to keep the host calls above from being mistaken for calls to adapt.
        if (widened.Count == 0) return;

        var text = RoutineCloner.FindMethod(host, nameof(TextMarshal.Text));
        for (var at = body.Instructions.Count - 1; at >= 0; at--)
        {
            var producer = body.Instructions[at];
            if (widened.Contains(producer) && producer.OpCode.Code != CilCode.Ldstr)
                body.Instructions.Insert(at + 1, new CilInstruction(CilOpCodes.Call, text));
        }
    }

    private static void Calls(CilInstruction instruction, MethodDefinition routine)
    {
        instruction.OpCode = CilOpCodes.Call;
        instruction.Operand = routine;
    }

    private static IMethodDescriptor Writing(
        ModuleDefinition module, IMethodDescriptor called, string name, TypeSignature run)
    {
        return new MemberReference(
            called.DeclaringType?.ToTypeDefOrRef(),
            name,
            MethodSignature.CreateStatic(module.CorLibTypeFactory.Void, [run]));
    }

    private static MethodDefinition GetEncoder(
        ModuleDefinition module,
        TypeDefinition host,
        Dictionary<string, MethodDefinition> spelt,
        string literal)
    {
        if (spelt.TryGetValue(literal, out var current)) return current;

        var run = module.CorLibTypeFactory.Char.MakeSzArrayType();
        var held = new FieldDefinition(
            $"{LiteralPrefix}{spelt.Count:x}Run",
            FieldAttributes.Assembly | FieldAttributes.Static,
            run);
        host.Fields.Add(held);

        var spelling = new MethodDefinition(
            $"{LiteralPrefix}{spelt.Count:x}",
            MethodAttributes.Assembly | MethodAttributes.Static | MethodAttributes.HideBySig,
            MethodSignature.CreateStatic(run));

        var code = new CilMethodBody();
        var loadResult = new CilInstruction(CilOpCodes.Ldsfld, held);
        code.Instructions.Add(CilOpCodes.Ldsfld, held);
        code.Instructions.Add(CilOpCodes.Brtrue, new CilInstructionLabel(loadResult));
        code.Instructions.Add(CilOpCodes.Ldc_I4, literal.Length);
        code.Instructions.Add(CilOpCodes.Newarr, module.CorLibTypeFactory.Char.ToTypeDefOrRef());
        for (var place = 0; place < literal.Length; place++)
        {
            code.Instructions.Add(CilOpCodes.Dup);
            code.Instructions.Add(CilOpCodes.Ldc_I4, place);
            code.Instructions.Add(CilOpCodes.Ldc_I4, (int)literal[place]);
            code.Instructions.Add(CilOpCodes.Stelem_I2);
        }

        code.Instructions.Add(CilOpCodes.Stsfld, held);
        code.Instructions.Add(loadResult);
        code.Instructions.Add(CilOpCodes.Ret);
        spelling.CilMethodBody = code;
        code.Instructions.OptimizeMacros();
        host.Methods.Add(spelling);
        spelt[literal] = spelling;

        return spelling;
    }

    private static bool IsElementOpcode(CilOpCode opcode)
    {
        return opcode.Code is CilCode.Newarr or CilCode.Ldelem or CilCode.Stelem or CilCode.Ldelema;
    }

    private static ITypeDefOrRef? ReplaceStringType(ModuleDefinition module, ITypeDefOrRef written, TypeSignature run)
    {
        var signature = written switch
        {
            TypeSpecification held => held.Signature,
            _ => written.IsTypeOf("System", "String") ? module.CorLibTypeFactory.String : null
        };

        return signature is not null && IsStringLike(signature)
            ? Substituted(signature, run).ToTypeDefOrRef()
            : null;
    }

    private static MethodDefinition? Resolved(IMethodDescriptor called)
    {
        return called.ContextModule?.RuntimeContext is { } context && called.TryResolve(context, out var definition)
            ? definition
            : null;
    }

    private static bool IsString(TypeSignature? type)
    {
        return type is CorLibTypeSignature { ElementType: ElementType.String };
    }

    private static bool Nests(TypeSignature? type)
    {
        return type switch
        {
            null or CorLibTypeSignature => false,
            GenericInstanceTypeSignature instance => instance.TypeArguments.Any(IsStringLike),
            SzArrayTypeSignature or ByReferenceTypeSignature => Nests(((TypeSpecificationSignature)type).BaseType),
            TypeSpecificationSignature nested => IsStringLike(nested.BaseType),
            _ => false
        };
    }

    private static bool IsStringLike(TypeSignature? type)
    {
        if (IsString(type)) return true;

        return type switch
        {
            null or CorLibTypeSignature => false,
            GenericInstanceTypeSignature instance => instance.TypeArguments.Any(IsStringLike),
            TypeSpecificationSignature nested => IsStringLike(nested.BaseType),
            _ => false
        };
    }

    /// <summary>Returns a type with every string in it replaced by a run. Arrays and references are followed.</summary>
    internal static TypeSignature Substituted(TypeSignature type, TypeSignature run)
    {
        return type switch
        {
            CorLibTypeSignature { ElementType: ElementType.String } => run,
            SzArrayTypeSignature array => Substituted(array.BaseType, run).MakeSzArrayType(),
            ByReferenceTypeSignature held => Substituted(held.BaseType, run).MakeByReferenceType(),
            _ => type
        };
    }

    // The host calls read as runs, the shimmed and other host calls and the instructions whose run is passed as a host
    // string.
    private sealed class Reading
    {
        private static readonly HashSet<CilInstruction> None = [];

        public Dictionary<string, string> Tabled { get; } = new(StringComparer.Ordinal);

        public HashSet<string> Shimmed { get; } = new(StringComparer.Ordinal);

        public HashSet<string> Others { get; } = new(StringComparer.Ordinal);

        public Dictionary<CilMethodBody, IReadOnlySet<CilInstruction>> Widened { get; } =
            new(ReferenceEqualityComparer.Instance);

        public bool Widens => Widened.Count > 0;

        public bool Literals { get; set; }

        public IReadOnlySet<CilInstruction> WidenedIn(CilMethodBody body)
        {
            return Widened.TryGetValue(body, out var producers) ? producers : None;
        }
    }
}
