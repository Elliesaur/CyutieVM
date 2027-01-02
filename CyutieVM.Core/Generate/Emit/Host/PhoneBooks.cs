using System.Numerics;
using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Collections;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Crypto.Primitives;

namespace CyutieVM.Core.Generate.Emit.Host;

/// <summary>
///     Calls routines by addresses that are looked up under a number. The place of an entry, its number and its address
///     are hidden with a value that is drawn in each run.
/// </summary>
internal sealed class PhoneBooks
{
    private const int WordBits = 64;
    private const int FewestPages = 8;
    private const int MixShift = 31;

    private readonly IlTarget _target;
    private readonly ModuleDefinition _module;
    private readonly CorLibTypeFactory _corlib;
    private readonly IMethodDescriptor? _draws;
    private readonly ulong _seed;
    private readonly FieldDefinition _key;
    private readonly MethodDefinition _adds;
    private int _books;

    public PhoneBooks(IlTarget target, IMethodDescriptor? draws, ulong seed)
    {
        _target = target;
        _module = target.Holder.DeclaringModule
                  ?? throw new EmissionException("This target's holder belongs to no module.");
        _corlib = _module.CorLibTypeFactory;
        _draws = draws;
        _seed = SeededRandom.Hash(seed, nameof(PhoneBooks));
        _key = Field(_corlib.UInt64);
        var words = _corlib.UInt64.MakeSzArrayType();
        _adds = Member(_corlib.Void, words, words, _corlib.Int32, _corlib.UInt64, _corlib.IntPtr);
        WriteAdding(_adds.CilMethodBody!);
    }

    private long Factor => unchecked((long)(SeededRandom.Hash(_seed, 1) | 1UL));

    /// <summary>Gives a routine a book over its entries and replaces its body with a call through the book.</summary>
    public void Write(MethodDefinition routine, IReadOnlyList<(long Number, MethodDefinition Runs)> entries)
    {
        var signature = routine.Signature!;
        if (entries.Any(entry => entry.Runs.Signature!.ToString() != signature.ToString()))
            throw new EmissionException($"'{routine.Name}' has a book with entries that are not called alike.");

        var pages = Math.Max(FewestPages, 2 * entries.Count);
        var bits = WordBits - BitOperations.LeadingZeroCount((ulong)pages - 1);
        var names = Field(_corlib.UInt64.MakeSzArrayType());
        var places = Field(_corlib.UInt64.MakeSzArrayType());
        WriteCall(routine, signature, WriteFilling(names, places, bits, entries), names, places, bits);
        _books++;
    }

    /// <summary>Adds the drawing of the key to the end of an initializer.</summary>
    public void AddOpening(CilInstructionCollection code)
    {
        code.InsertRange(
            code.Count - 1,
            [
                _draws is null
                    ? new CilInstruction(CilOpCodes.Ldc_I8, unchecked((long)SeededRandom.Hash(_seed, 2)))
                    : new CilInstruction(CilOpCodes.Call, _draws),
                new CilInstruction(CilOpCodes.Ldc_I8, unchecked((long)SeededRandom.Hash(_seed, 3))),
                new CilInstruction(CilOpCodes.Xor),
                new CilInstruction(CilOpCodes.Ldc_I8, Factor),
                new CilInstruction(CilOpCodes.Mul),
                new CilInstruction(CilOpCodes.Stsfld, _key)
            ]);
    }

    private MethodDefinition WriteFilling(
        FieldDefinition names,
        FieldDefinition places,
        int bits,
        IReadOnlyList<(long Number, MethodDefinition Runs)> entries)
    {
        var words = _corlib.UInt64.MakeSzArrayType();
        var fills = Member(_corlib.Void);
        var body = fills.CilMethodBody!;
        var written = Local(body, words);
        var addresses = Local(body, words);
        var code = body.Instructions;
        foreach (var local in new[] { written, addresses })
        {
            code.Add(CilOpCodes.Ldc_I4, 1 << bits);
            code.Add(CilOpCodes.Newarr, _corlib.UInt64.ToTypeDefOrRef());
            code.Add(CilOpCodes.Stloc, local);
        }

        var ordered = entries.ToArray();
        new SeededRandom(SeededRandom.Hash(_seed, 4, (ulong)_books)).Shuffle<(long, MethodDefinition)>(ordered);
        foreach (var (number, runs) in ordered)
        {
            code.Add(CilOpCodes.Ldloc, written);
            code.Add(CilOpCodes.Ldloc, addresses);
            code.Add(CilOpCodes.Ldc_I4, bits);
            code.Add(CilOpCodes.Ldc_I8, number);
            code.Add(CilOpCodes.Ldftn, runs);
            code.Add(CilOpCodes.Call, _adds);
        }

        // Threads that fill a book at once write the same entries. Whoever sees the names also sees the places.
        code.Add(CilOpCodes.Ldloc, addresses);
        code.Add(CilOpCodes.Volatile);
        code.Add(CilOpCodes.Stsfld, places);
        code.Add(CilOpCodes.Ldloc, written);
        code.Add(CilOpCodes.Volatile);
        code.Add(CilOpCodes.Stsfld, names);
        code.Add(CilOpCodes.Ret);

        return fills;
    }

    // Takes the names, the places, the bits of their length, a number and an address. An entry goes to the next free
    // page.
    private void WriteAdding(CilMethodBody body)
    {
        var page = Local(body, _corlib.Int32);
        var code = body.Instructions;
        var owner = body.Owner!;
        AddPage(code, owner.Parameters[3], () => code.Add(CilOpCodes.Ldarg, owner.Parameters[2]));
        code.Add(CilOpCodes.Stloc, page);
        var free = new CilInstructionLabel();
        var tests = code.Add(CilOpCodes.Ldarg_0);
        code.Add(CilOpCodes.Ldloc, page);
        code.Add(CilOpCodes.Ldelem_I8);
        code.Add(CilOpCodes.Brfalse, free);
        AddNext(code, page, () => code.Add(CilOpCodes.Ldarg_0));
        code.Add(CilOpCodes.Br, tests.CreateLabel());

        free.Instruction = code.Add(CilOpCodes.Ldarg_0);
        code.Add(CilOpCodes.Ldloc, page);
        AddName(code, owner.Parameters[3]);
        code.Add(CilOpCodes.Stelem_I8);
        code.Add(CilOpCodes.Ldarg_1);
        code.Add(CilOpCodes.Ldloc, page);
        code.Add(CilOpCodes.Ldarg, owner.Parameters[4]);
        code.Add(CilOpCodes.Conv_U8);
        AddMask(code, owner.Parameters[3]);
        code.Add(CilOpCodes.Xor);
        code.Add(CilOpCodes.Stelem_I8);
        code.Add(CilOpCodes.Ret);
    }

    private void WriteCall(
        MethodDefinition routine,
        MethodSignature signature,
        MethodDefinition fills,
        FieldDefinition names,
        FieldDefinition places,
        int bits)
    {
        var body = new CilMethodBody { InitializeLocals = true };
        routine.CilMethodBody = body;
        var page = Local(body, _corlib.Int32);
        var name = Local(body, _corlib.UInt64);
        var code = body.Instructions;
        var number = routine.Parameters[0];
        var written = new CilInstructionLabel();
        code.Add(CilOpCodes.Volatile);
        code.Add(CilOpCodes.Ldsfld, names);
        code.Add(CilOpCodes.Brtrue, written);
        code.Add(CilOpCodes.Call, fills);
        written.Instruction = code.Add(CilOpCodes.Nop);
        AddPage(code, number, () => code.Add(CilOpCodes.Ldc_I4, bits));
        code.Add(CilOpCodes.Stloc, page);

        var found = new CilInstructionLabel();
        var absent = new CilInstructionLabel();
        var tests = code.Add(CilOpCodes.Ldsfld, names);
        code.Add(CilOpCodes.Ldloc, page);
        code.Add(CilOpCodes.Ldelem_I8);
        code.Add(CilOpCodes.Stloc, name);
        code.Add(CilOpCodes.Ldloc, name);
        AddName(code, number);
        code.Add(CilOpCodes.Beq, found);
        code.Add(CilOpCodes.Ldloc, name);
        code.Add(CilOpCodes.Brfalse, absent);
        AddNext(code, page, () => code.Add(CilOpCodes.Ldsfld, names));
        code.Add(CilOpCodes.Br, tests.CreateLabel());

        found.Instruction = code.Add(CilOpCodes.Nop);
        foreach (var parameter in routine.Parameters) code.Add(CilOpCodes.Ldarg, parameter);

        code.Add(CilOpCodes.Ldsfld, places);
        code.Add(CilOpCodes.Ldloc, page);
        code.Add(CilOpCodes.Ldelem_I8);
        AddMask(code, number);
        code.Add(CilOpCodes.Xor);
        code.Add(CilOpCodes.Conv_I);
        code.Add(
            CilOpCodes.Calli,
            new StandAloneSignature(MethodSignature.CreateStatic(signature.ReturnType, signature.ParameterTypes)));
        code.Add(CilOpCodes.Ret);

        absent.Instruction = code.Add(CilOpCodes.Ldnull);
        code.Add(CilOpCodes.Throw);
    }

    private void AddPage(CilInstructionCollection code, Parameter number, Action addBits)
    {
        AddName(code, number);
        code.Add(CilOpCodes.Ldc_I8, Factor);
        code.Add(CilOpCodes.Mul);
        code.Add(CilOpCodes.Ldc_I4, WordBits);
        addBits();
        code.Add(CilOpCodes.Sub);
        code.Add(CilOpCodes.Shr_Un);
        code.Add(CilOpCodes.Conv_I4);
    }

    private static void AddNext(CilInstructionCollection code, CilLocalVariable page, Action addNames)
    {
        code.Add(CilOpCodes.Ldloc, page);
        code.Add(CilOpCodes.Ldc_I4_1);
        code.Add(CilOpCodes.Add);
        addNames();
        code.Add(CilOpCodes.Ldlen);
        code.Add(CilOpCodes.Conv_I4);
        code.Add(CilOpCodes.Ldc_I4_1);
        code.Add(CilOpCodes.Sub);
        code.Add(CilOpCodes.And);
        code.Add(CilOpCodes.Stloc, page);
    }

    private void AddName(CilInstructionCollection code, Parameter number)
    {
        code.Add(CilOpCodes.Ldarg, number);
        code.Add(CilOpCodes.Ldsfld, _key);
        code.Add(CilOpCodes.Xor);
    }

    private void AddMask(CilInstructionCollection code, Parameter number)
    {
        code.Add(CilOpCodes.Ldarg, number);
        code.Add(CilOpCodes.Ldsfld, _key);
        code.Add(CilOpCodes.Add);
        code.Add(CilOpCodes.Ldc_I8, unchecked((long)(SeededRandom.Hash(_seed, 5) | 1UL)));
        code.Add(CilOpCodes.Mul);
        code.Add(CilOpCodes.Dup);
        code.Add(CilOpCodes.Ldc_I4, MixShift);
        code.Add(CilOpCodes.Shr_Un);
        code.Add(CilOpCodes.Xor);
    }

    private FieldDefinition Field(TypeSignature type)
    {
        var field = new FieldDefinition(_target.NextName(), EngineAccess.Field, type);
        _target.Holder.Fields.Add(field);

        return field;
    }

    private MethodDefinition Member(TypeSignature returned, params TypeSignature[] takes)
    {
        var member = new MethodDefinition(
            _target.NextName(), EngineAccess.Member, MethodSignature.CreateStatic(returned, takes))
        {
            CilMethodBody = new CilMethodBody { InitializeLocals = true }
        };
        _target.Holder.Methods.Add(member);

        return member;
    }

    private static CilLocalVariable Local(CilMethodBody body, TypeSignature type)
    {
        var local = new CilLocalVariable(type);
        body.LocalVariables.Add(local);

        return local;
    }
}
