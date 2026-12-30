using System.Runtime.CompilerServices;
using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Generate.Emit;

/// <summary>Names the entry that a guard of this engine calls to make the object it refuses with.</summary>
internal static class EngineRefusal
{
    public const string Named = "engine-refused";

    public const string NoActivationRoom = "no-room-for-an-activation";

    public const string KeyBytesKindMismatch = "the-material-states-another-kind";

    public const string AllSuspensionsOutstanding = "every-suspension-is-outstanding";

    public const string NoProgramRoutine = "no-routine-stands-for-the-program";

    public const string NoRoutineBody = "no-body-was-written-for-this-routine";

    public const string MissingHostSide = "no-far-side-was-written-for-this-host-call";

    public const string FaultEscaped = "a-fault-left-the-machine";

    public const string NamesMismatch = "the-names-are-not-the-ones-the-build-wrote";

    private const string Constructor = ".ctor";

    private static readonly ConditionalWeakTable<IEngineTarget, RefusalWords> Declared = new();

    /// <summary>Gets every kind in the order their values are chosen.</summary>
    public static IReadOnlyList<string> Kinds { get; } =
    [
        NoActivationRoom,
        KeyBytesKindMismatch,
        AllSuspensionsOutstanding,
        NoProgramRoutine,
        FaultEscaped,
        NoRoutineBody,
        MissingHostSide,
        NamesMismatch
    ];

    /// <summary>Gets the shape of the callee. It returns an object the host holds or a new one.</summary>
    public static ApiMethod Shaped { get; } =
        new(
            Named, true, MeaningType.Reference,
            [MeaningType.Reference, WordMasks.Word, WordMasks.Word]);

    /// <summary>Declares the entry on one target before any reader containing a guard of it is emitted.</summary>
    public static ApiMethod Declare(IEngineTarget target, RefusalWords words)
    {
        Declared.AddOrUpdate(target, words);

        return target.DeclareHostCall(Named, Shaped.Result, Shaped.Parameters);
    }

    /// <summary>Writes a guard that returns the object the host makes for its refusal.</summary>
    public static void Raise(
        IEngineTarget target, string refusal, MeaningValue? held = null, MeaningValue? carrier = null)
    {
        if (!Kinds.Contains(refusal, StringComparer.Ordinal))
            throw new EmissionException($"No guard of this engine refuses by '{refusal}'.");

        var nothing = target.Constant(MeaningType.Reference, 0);
        if (FindHostCall(target) is not { } entry)
        {
            target.Raise(held ?? nothing);

            return;
        }

        target.Raise(
            target.Call(
                entry,
                [
                    held ?? nothing,
                    target.Constant(WordMasks.Word, Wording(target, refusal)),
                    carrier ?? target.Constant(WordMasks.Word, 0)
                ])
            ?? throw new EmissionException(
                $"The refusal '{refusal}' returns with a thing the host makes and this entry returned none."));
    }

    /// <summary>Writes one member of the engine that does nothing except refuse with the given kind.</summary>
    public static void Refuses(IlTarget target, MethodDefinition side, string refusal)
    {
        if (!Kinds.Contains(refusal, StringComparer.Ordinal))
            throw new EmissionException($"No guard of this engine refuses by '{refusal}'.");

        var body = new CilMethodBody();
        side.CilMethodBody = body;
        var il = body.Instructions;
        il.Add(CilOpCodes.Ldnull);
        if (target.Supplied(Named) is { } entry)
        {
            il.Add(CilOpCodes.Ldc_I8, Wording(target, refusal));
            il.Add(CilOpCodes.Ldc_I8, 0L);
            il.Add(CilOpCodes.Call, entry);
        }

        il.Add(CilOpCodes.Throw);
        il.CalculateOffsets();
    }

    /// <summary>
    ///     Writes a raise of one refusal into a body being written and leaves the stack empty. The kind must be one
    ///     that <see cref="Kinds" /> names.
    /// </summary>
    public static void Throws(IlTarget target, CilInstructionCollection il, string refusal)
    {
        if (!Kinds.Contains(refusal, StringComparer.Ordinal))
            throw new EmissionException($"No guard of this engine refuses by '{refusal}'.");

        il.Add(CilOpCodes.Ldnull);
        if (target.Supplied(Named) is { } entry)
        {
            il.Add(CilOpCodes.Ldc_I8, Wording(target, refusal));
            il.Add(CilOpCodes.Ldc_I8, 0L);
            il.Add(CilOpCodes.Call, entry);
        }

        il.Add(CilOpCodes.Throw);
    }

    /// <summary>Writes the callee that makes the object for one refusal and supplies it.</summary>
    public static MethodDefinition SupplyTo(
        IlTarget target, RefusalWords words, IReadOnlyList<(long Carrier, string Thrown)> chains)
    {
        var module = target.Holder.DeclaringModule
            ?? throw new EmissionException("This target's holder belongs to no module.");

        var corlib = module.CorLibTypeFactory;
        var refusing = Refusing(target, module);
        var side = new MethodDefinition(
            target.NextName(),
            EngineAccess.Member,
            MethodSignature.CreateStatic(
                corlib.Object, [corlib.Object, corlib.Int64, corlib.Int64]));

        target.Holder.Methods.Add(side);

        var body = new CilMethodBody();
        side.CilMethodBody = body;
        var il = body.Instructions;
        var made = new CilInstructionLabel();
        var refused = new CilInstructionLabel();

        il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Brfalse, made);
        il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Ret);

        // A fault that escaped with no object is made as the chain it was raised under when the carrier names a chain
        // this build's programs declare. Every other carrier uses the refusal's own object.
        made.Instruction = il.Add(CilOpCodes.Nop);
        foreach (var (carrier, thrown) in chains)
        {
            var beyond = new CilInstructionLabel();
            il.Add(CilOpCodes.Ldarg_1);
            il.Add(CilOpCodes.Ldc_I8, words.Of(FaultEscaped));
            il.Add(CilOpCodes.Bne_Un, beyond);
            il.Add(CilOpCodes.Ldarg_2);
            il.Add(CilOpCodes.Ldc_I8, carrier);
            il.Add(CilOpCodes.Bne_Un, beyond);
            il.Add(CilOpCodes.Newobj, HostFaults.ConstructorOf(module, thrown));
            il.Add(CilOpCodes.Ret);
            beyond.Instruction = il.Add(CilOpCodes.Nop);
        }

        // The value of a refusal kind selects what is made. A value for which this entry declares no kind makes
        // nothing.
        foreach (var word in words.Every)
        {
            il.Add(CilOpCodes.Ldarg_1);
            il.Add(CilOpCodes.Ldc_I8, word);
            il.Add(CilOpCodes.Beq, refused);
        }

        il.Add(CilOpCodes.Ldnull);
        il.Add(CilOpCodes.Ret);

        refused.Instruction = il.Add(CilOpCodes.Ldarg_1);
        il.Add(CilOpCodes.Newobj, refusing);
        il.Add(CilOpCodes.Ret);
        il.OptimizeMacros();

        target.Supply(Named, side);

        return side;
    }

    private static ApiMethod? FindHostCall(IEngineTarget target)
    {
        foreach (var hostCall in target.HostCalls)
            if (string.Equals(hostCall.Name, Named, StringComparison.Ordinal))
                return hostCall;

        return null;
    }

    /// <summary>Returns the value one target's entry declares for a refusal.</summary>
    public static long Wording(IEngineTarget target, string refusal)
    {
        return Declared.TryGetValue(target, out var words)
            ? words.Of(refusal)
            : throw new EmissionException(
                $"This target's entry was not declared and no value declares the refusal '{refusal}' on it.");
    }

    private static MethodDefinition Refusing(IlTarget target, ModuleDefinition module)
    {
        var corlib = module.CorLibTypeFactory;
        var stands = typeof(Exception);
        var type = target.Declaring(module.DefaultImporter.ImportType(stands));

        var kind = new FieldDefinition(target.NextName(), FieldAttributes.Assembly, corlib.Int64);
        type.Fields.Add(kind);

        var made = new MethodDefinition(
            Constructor,
            MethodAttributes.Assembly | MethodAttributes.HideBySig | MethodAttributes.SpecialName
            | MethodAttributes.RuntimeSpecialName,
            MethodSignature.CreateInstance(corlib.Void, [corlib.Int64]));

        type.Methods.Add(made);

        var body = new CilMethodBody();
        made.CilMethodBody = body;
        var il = body.Instructions;
        il.Add(CilOpCodes.Ldarg_0);
        il.Add(
            CilOpCodes.Call,
            module.DefaultImporter.ImportMethod(
                stands.GetConstructor(Type.EmptyTypes)
                ?? throw new EmissionException("The host's fault type is made by no empty constructor.")));

        il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Ldarg_1);
        il.Add(CilOpCodes.Stfld, kind);
        il.Add(CilOpCodes.Ret);
        il.OptimizeMacros();

        return made;
    }
}
