using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;

namespace CyutieVM.Core.Generate.Emit.Host;

/// <summary>
///     Has a member run by one of several framework helpers that take a delegate. The framework is then between the
///     engine and the call. None of the helpers changes an exception that passes through.
/// </summary>
internal sealed class HelpingHands
{
    private const ulong PickFactor = 0xD1B54A32D192ED03UL;
    private const int PickShift = 61;

    private readonly IlTarget _target;
    private readonly ModuleDefinition _module;
    private readonly TypeSignature _word;
    private readonly FieldDefinition _result;
    private readonly FieldDefinition _picked;

    public HelpingHands(IlTarget target, ModuleDefinition module)
    {
        _target = target;
        _module = module;
        _word = module.CorLibTypeFactory.UInt64;
        _result = Field(_word);
        _picked = Field(_word);
        if (target.Isolates) _result.CustomAttributes.Add(ThreadStatic(module));
    }

    public static CustomAttribute ThreadStatic(ModuleDefinition module)
    {
        return new CustomAttribute((ICustomAttributeType)module.DefaultImporter.ImportMethod(
            typeof(ThreadStaticAttribute).GetConstructor(Type.EmptyTypes)
            ?? throw new EmissionException("The host has no thread static attribute.")));
    }

    /// <summary>Writes a member that takes a word, has a helper pass it to another and returns its result.</summary>
    public MethodDefinition Lend(MethodDefinition serves)
    {
        var acts = Wrapped(serves, _module.CorLibTypeFactory.Void);
        var tells = Wrapped(serves, _module.CorLibTypeFactory.Boolean);
        (string Helper, Type Delegate, MethodDefinition Runs)[] hands =
        [
            (nameof(Array.ForEach), typeof(Action<ulong>), acts),
            (nameof(Array.Exists), typeof(Predicate<ulong>), tells),
            (nameof(Array.FindIndex), typeof(Predicate<ulong>), tells),
            (nameof(Array.TrueForAll), typeof(Predicate<ulong>), tells)
        ];

        var lends = Member(_word);
        var body = new CilMethodBody { InitializeLocals = true };
        lends.CilMethodBody = body;
        var words = new CilLocalVariable(_word.MakeSzArrayType());
        body.LocalVariables.Add(words);
        var code = body.Instructions;
        code.Add(CilOpCodes.Ldc_I4_1);
        code.Add(CilOpCodes.Newarr, _word.ToTypeDefOrRef());
        code.Add(CilOpCodes.Stloc, words);
        code.Add(CilOpCodes.Ldloc, words);
        code.Add(CilOpCodes.Ldc_I4_0);
        code.Add(CilOpCodes.Ldarg_0);
        code.Add(CilOpCodes.Stelem_I8);

        // The address of the local differs from run to run.
        code.Add(CilOpCodes.Ldsfld, _picked);
        code.Add(CilOpCodes.Ldloca, words);
        code.Add(CilOpCodes.Conv_U8);
        code.Add(CilOpCodes.Add);
        code.Add(CilOpCodes.Ldc_I8, unchecked((long)PickFactor));
        code.Add(CilOpCodes.Mul);
        code.Add(CilOpCodes.Dup);
        code.Add(CilOpCodes.Stsfld, _picked);
        code.Add(CilOpCodes.Ldc_I4, PickShift);
        code.Add(CilOpCodes.Shr_Un);
        code.Add(CilOpCodes.Ldc_I4, hands.Length - 1);
        code.Add(CilOpCodes.Conv_I8);
        code.Add(CilOpCodes.And);
        code.Add(CilOpCodes.Conv_I4);

        var starts = hands.Select(_ => new CilInstruction(CilOpCodes.Ldloc, words)).ToArray();
        var answers = new CilInstruction(CilOpCodes.Ldsfld, _result);
        code.Add(CilOpCodes.Switch, starts.Select(ICilLabel (start) => start.CreateLabel()).ToList());
        for (var at = 0; at < hands.Length; at++)
        {
            var (helper, type, runs) = hands[at];
            code.Add(starts[at]);
            AddDelegate(code, type, runs);
            var called = typeof(Array).GetMethods()
                .First(method => method.Name == helper && method.GetParameters().Length == 2)
                .MakeGenericMethod(typeof(ulong));
            code.Add(CilOpCodes.Call, _module.DefaultImporter.ImportMethod(called));
            if (called.ReturnType != typeof(void)) code.Add(CilOpCodes.Pop);

            code.Add(CilOpCodes.Br, answers.CreateLabel());
        }

        code.Add(answers);
        code.Add(CilOpCodes.Ret);

        return lends;
    }

    // The delegate is made once and kept.
    private void AddDelegate(CilInstructionCollection code, Type type, MethodDefinition runs)
    {
        var importer = _module.DefaultImporter;
        var kept = Field(importer.ImportTypeSignature(type));
        var made = new CilInstruction(CilOpCodes.Nop);
        code.Add(CilOpCodes.Ldsfld, kept);
        code.Add(CilOpCodes.Dup);
        code.Add(CilOpCodes.Brtrue, made.CreateLabel());
        code.Add(CilOpCodes.Pop);
        code.Add(CilOpCodes.Ldnull);
        code.Add(CilOpCodes.Ldftn, runs);
        code.Add(CilOpCodes.Newobj, importer.ImportMethod(type.GetConstructors()[0]));
        code.Add(CilOpCodes.Dup);
        code.Add(CilOpCodes.Stsfld, kept);
        code.Add(made);
    }

    private MethodDefinition Wrapped(MethodDefinition serves, TypeSignature returned)
    {
        var wrapped = Member(returned);
        wrapped.CilMethodBody = new CilMethodBody();
        var code = wrapped.CilMethodBody.Instructions;
        code.Add(CilOpCodes.Ldarg_0);
        code.Add(CilOpCodes.Call, serves);
        code.Add(CilOpCodes.Stsfld, _result);
        if (returned.ElementType != ElementType.Void) code.Add(CilOpCodes.Ldc_I4_1);

        code.Add(CilOpCodes.Ret);

        return wrapped;
    }

    private MethodDefinition Member(TypeSignature returned)
    {
        var member = new MethodDefinition(
            _target.NextName(), EngineAccess.Member, MethodSignature.CreateStatic(returned, [_word]));
        _target.Holder.Methods.Add(member);

        return member;
    }

    private FieldDefinition Field(TypeSignature type)
    {
        var field = new FieldDefinition(_target.NextName(), EngineAccess.Field, type);
        _target.Holder.Fields.Add(field);

        return field;
    }
}
