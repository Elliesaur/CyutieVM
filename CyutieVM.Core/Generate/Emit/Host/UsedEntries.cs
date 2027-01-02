using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Providers;
using CyutieVM.Core.Generate.Providers.Boundary;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Emit.Host;

/// <summary>Declares a callee for each host call of one build and writes each once the readers are emitted.</summary>
internal sealed class UsedEntries
{
    private readonly IReadOnlyList<CrossedShape> _hostCalls;
    private readonly IReadOnlyList<MethodDefinition> _sides;

    private UsedEntries(
        IReadOnlyList<CrossedShape> hostCalls, IReadOnlyList<MethodDefinition> sides, int entries)
    {
        _hostCalls = hostCalls;
        _sides = sides;
        Entries = entries;
    }

    /// <summary>Gets the number of entries the chosen Boundary form declares over this build's host calls.</summary>
    public int Entries { get; }

    public static UsedEntries Declared(
        IlTarget target,
        EngineEmission emission,
        IBoundaryForm form,
        FormParameters parameters)
    {
        var module = target.Holder.DeclaringModule
            ?? throw new EmissionException("This target's holder belongs to no module.");

        var set = emission.Description.Set;
        var hostCalls = Boundaries.HostCall(set);
        var declared = form.Declaring(parameters, set);
        var apiece = declared.Count == hostCalls.Count;
        List<MethodDefinition> sides = [];

        for (var at = 0; at < hostCalls.Count; at++)
            sides.Add(
                Declaring(
                    target,
                    module,
                    apiece ? declared[at].Result : Boundaries.Word,
                    hostCalls[at].Words));

        AddAllEntries(target, module, emission, form, parameters, declared, hostCalls, sides);

        return new UsedEntries(hostCalls, sides, declared.Count);
    }

    public CrossedHostCallees Wrote(IlTarget target, EngineEmission emission, EngineBuild build)
    {
        var module = target.Holder.DeclaringModule
            ?? throw new EmissionException("This target's holder belongs to no module.");

        var reach = new HostCalleeAccess(target, build, emission.Types, emission.Guarded, emission.Seed);
        var returned = 0;
        Dictionary<string, int> refused = new(StringComparer.Ordinal);

        for (var at = 0; at < _hostCalls.Count; at++)
        {
            var why = Reaching(module, _sides[at], _hostCalls[at], at, emission, reach);
            if (why is null)
            {
                returned++;

                continue;
            }

            var said = $"{why}. {emission.Reached.OfHostCall(_hostCalls[at].Named)}";
            refused[said] = refused.TryGetValue(said, out var already) ? already + 1 : 1;
            EngineRefusal.Refuses(
                target, _sides[at], EngineRefusal.MissingHostSide);
        }

        return new CrossedHostCallees(Entries, _hostCalls.Count, returned, refused);
    }

    private static TypeSignature SignatureFor(ModuleDefinition module, MeaningType type)
    {
        var corlib = module.CorLibTypeFactory;
        if (type.IsReference) return corlib.Object;
        if (type.IsFloating) return type.Bits == 32 ? corlib.Single : corlib.Double;

        return type.Bits switch
        {
            1 => corlib.Boolean,
            8 => type.IsSigned ? corlib.SByte : corlib.Byte,
            16 => type.IsSigned ? corlib.Int16 : corlib.UInt16,
            32 => type.IsSigned ? corlib.Int32 : corlib.UInt32,
            64 => type.IsSigned ? corlib.Int64 : corlib.UInt64,
            _ => throw new EmissionException($"No host type contains a value of {type.Bits} bits.")
        };
    }

    private static MethodDefinition Declaring(
        IlTarget target, ModuleDefinition module, MeaningType? resultType, int words)
    {
        var word = SignatureFor(module, Boundaries.Word);
        var side = new MethodDefinition(
            target.NextName(),
            EngineAccess.Member,
            MethodSignature.CreateStatic(
                resultType is null ? module.CorLibTypeFactory.Void : SignatureFor(module, resultType),
                [.. Enumerable.Range(0, words).Select(_ => word)]));

        target.Holder.Methods.Add(side);

        return side;
    }

    private static string? Reaching(
        ModuleDefinition module,
        MethodDefinition side,
        CrossedShape hostCall,
        int at,
        EngineEmission emission,
        HostCalleeAccess reach)
    {
        if (at < Boundaries.Served.Count) return HostServices.Wrote(module, side, hostCall, reach);

        if (!emission.Resolved.TryGetValue(hostCall.Named, out var member))
            return $"'{hostCall.Named}': no member of the module declares what this host call reaches";

        var why = HostCallee.Wrote(
            module, side, member, hostCall, reach.Handles, emission.Dissolved,
            hostCall.Named.EndsWith(HostCallee.Directly, StringComparison.Ordinal));

        if (why is not null) return $"'{hostCall.Named}': {why}";

        if (reach.Kept is { } kept && RestingCalls.Contains(member))
        {
            // Somebody who waits for the program to stand still should find none of its numbers. Writes they make then
            // are looked for before the program goes on.
            var il = side.CilMethodBody!.Instructions;
            il.InsertRange(il.Count - 1, kept.LookAfterRest());
            il.InsertRange(0, kept.DropAtRest());
        }

        return null;
    }

    private static void AddAllEntries(
        IlTarget target,
        ModuleDefinition module,
        EngineEmission emission,
        IBoundaryForm form,
        FormParameters parameters,
        IReadOnlyList<ApiMethod> declared,
        IReadOnlyList<CrossedShape> hostCalls,
        IReadOnlyList<MethodDefinition> sides)
    {
        var entries = Realising(target, module, emission, form, parameters, declared, hostCalls, sides);
        var run = emission.Run;
        for (var at = 0; at < declared.Count; at++)
        for (var slot = 0; slot < run.Count; slot++)
            target.Supply(SlotRun.Qualified(declared[at].Name, run.Absolute(slot)), entries[at]);
    }

    private static IReadOnlyList<MethodDefinition> Realising(
        IlTarget target,
        ModuleDefinition module,
        EngineEmission emission,
        IBoundaryForm form,
        FormParameters parameters,
        IReadOnlyList<ApiMethod> declared,
        IReadOnlyList<CrossedShape> hostCalls,
        IReadOnlyList<MethodDefinition> sides)
    {
        if (declared.Count == hostCalls.Count) return sides;

        var set = emission.Description.Set;
        List<MethodDefinition> entries = [];
        var reached = 0;
        foreach (var entry in declared)
        {
            List<CrossedShape> named = [];
            List<MethodDefinition> behind = [];
            for (var at = 0; at < hostCalls.Count; at++)
            {
                if (!string.Equals(
                        form.Names(hostCalls[at].Named, parameters, set), entry.Name, StringComparison.Ordinal))
                    continue;

                named.Add(hostCalls[at]);
                behind.Add(sides[at]);
            }

            if (named.Count == 0)
                throw new EmissionException(
                    $"The Boundary form '{form.Form}' declares the entry '{entry.Name}' and names no host call "
                    + "through it.");

            var member = Declaring(target, module, entry.Result, entry.Parameters.Count);
            Dispatches(target, module, emission, form, parameters, named, behind, member);
            entries.Add(member);
            reached += named.Count;
        }

        if (reached == hostCalls.Count) return entries;

        throw new EmissionException(
            $"The Boundary form '{form.Form}' declares {declared.Count} entries over {hostCalls.Count} host calls but "
            + $"names only {reached} of them through those entries. A host call arrives at no entry.");
    }

    private static void Dispatches(
        IlTarget target,
        ModuleDefinition module,
        EngineEmission emission,
        IBoundaryForm form,
        FormParameters parameters,
        IReadOnlyList<CrossedShape> hostCalls,
        IReadOnlyList<MethodDefinition> sides,
        MethodDefinition member)
    {
        if (member.Parameters.Count != 3)
            throw new EmissionException(
                $"The Boundary form '{form.Form}' declares one entry over {member.Parameters.Count} values but a "
                + "dispatcher reads the value that distinguishes a host call, the position and the value.");

        var word = SignatureFor(module, Boundaries.Word);
        var staged = new FieldDefinition(target.NextName(), EngineAccess.Field, word.MakeSzArrayType());

        target.Holder.Fields.Add(staged);

        if (target.Isolates) staged.CustomAttributes.Add(HelpingHands.ThreadStatic(module));

        var widest = 1;
        foreach (var hostCall in hostCalls) widest = Math.Max(widest, hostCall.Words);

        var body = new CilMethodBody();
        member.CilMethodBody = body;
        var il = body.Instructions;
        var ready = new CilInstructionLabel();
        var stage = new CilInstructionLabel();

        il.Add(CilOpCodes.Ldsfld, staged);
        il.Add(CilOpCodes.Brtrue, ready);
        il.Add(CilOpCodes.Ldc_I4, widest);
        il.Add(CilOpCodes.Newarr, word.ToTypeDefOrRef());
        il.Add(CilOpCodes.Stsfld, staged);
        ready.Instruction = il.Add(CilOpCodes.Nop);
        var seals = form.SealsOf(parameters);
        var letter = seals is null ? null : Opened(body, word, seals);
        var lent = form.BorrowsHands
            ? Lent(target, module, emission, form, parameters, hostCalls, sides, staged)
            : null;

        for (var at = 0; at < hostCalls.Count; at++)
        {
            var next = new CilInstructionLabel();
            il.Add(CilOpCodes.Ldarg_0);
            il.Add(
                CilOpCodes.Ldc_I8,
                form.Selecting(hostCalls[at].Named, parameters, emission.Description.Set));

            il.Add(CilOpCodes.Bne_Un, next);
            il.Add(CilOpCodes.Ldarg_1);
            il.Add(CilOpCodes.Ldc_I8, (long)hostCalls[at].Words);
            il.Add(CilOpCodes.Bne_Un, stage);

            if (lent is null)
            {
                AddCall(il, staged, hostCalls[at], sides[at]);
            }
            else
            {
                il.Add(CilOpCodes.Ldarg_0);
                il.Add(CilOpCodes.Call, lent);
            }

            if (letter is not null) AddSeal(il, seals!, letter, OneTimeLettersProvider.ResultSeal);

            il.Add(CilOpCodes.Ret);
            next.Instruction = il.Add(CilOpCodes.Nop);
        }

        il.Add(CilOpCodes.Ldnull);
        il.Add(CilOpCodes.Throw);

        stage.Instruction = il.Add(CilOpCodes.Ldsfld, staged);
        il.Add(CilOpCodes.Ldarg_1);
        il.Add(CilOpCodes.Conv_I4);
        il.Add(CilOpCodes.Ldarg_2);
        il.Add(CilOpCodes.Stelem_I8);
        il.Add(CilOpCodes.Ldc_I4_0);
        il.Add(CilOpCodes.Conv_U8);
        il.Add(CilOpCodes.Ret);
        il.OptimizeMacros();
    }

    private static void AddCall(
        CilInstructionCollection il, FieldDefinition staged, CrossedShape hostCall, MethodDefinition side)
    {
        for (var which = 0; which < hostCall.Words; which++)
        {
            il.Add(CilOpCodes.Ldsfld, staged);
            il.Add(CilOpCodes.Ldc_I4, which);
            il.Add(CilOpCodes.Ldelem_I8);
        }

        il.Add(CilOpCodes.Call, side);
    }

    /// <summary>
    ///     Writes what opens a sealed letter into the arguments an open one has. Returns the local with its number.
    /// </summary>
    private static CilLocalVariable Opened(CilMethodBody body, TypeSignature word, WordMixer seals)
    {
        var letter = new CilLocalVariable(word);
        body.LocalVariables.Add(letter);
        var (number, address, value) = (body.Owner!.Parameters[0], body.Owner.Parameters[1], body.Owner.Parameters[2]);
        var il = body.Instructions;
        il.Add(CilOpCodes.Ldarg, number);
        il.Add(CilOpCodes.Stloc, letter);

        il.Add(CilOpCodes.Ldarg, address);
        AddSeal(il, seals, letter, OneTimeLettersProvider.AddressSeal);
        il.Add(CilOpCodes.Dup);
        il.Add(CilOpCodes.Ldc_I4, OneTimeLettersProvider.PlaceBits);
        il.Add(CilOpCodes.Shr_Un);
        il.Add(CilOpCodes.Starg, number);
        il.Add(CilOpCodes.Ldc_I8, (1L << OneTimeLettersProvider.PlaceBits) - 1);
        il.Add(CilOpCodes.And);
        il.Add(CilOpCodes.Starg, address);

        il.Add(CilOpCodes.Ldarg, value);
        AddSeal(il, seals, letter, OneTimeLettersProvider.ValueSeal);
        il.Add(CilOpCodes.Starg, value);

        return letter;
    }

    private static void AddSeal(CilInstructionCollection il, WordMixer seals, CilLocalVariable letter, long seal)
    {
        il.Add(CilOpCodes.Ldloc, letter);
        il.Add(CilOpCodes.Ldc_I8, seal);
        seals.AddMix(il);
        il.Add(CilOpCodes.Xor);
    }

    /// <summary>Writes the member that takes a service and has a framework helper call it.</summary>
    private static MethodDefinition Lent(
        IlTarget target,
        ModuleDefinition module,
        EngineEmission emission,
        IBoundaryForm form,
        FormParameters parameters,
        IReadOnlyList<CrossedShape> hostCalls,
        IReadOnlyList<MethodDefinition> sides,
        FieldDefinition staged)
    {
        var serves = Declaring(target, module, Boundaries.Word, 1);
        serves.CilMethodBody = new CilMethodBody();
        var il = serves.CilMethodBody.Instructions;
        for (var at = 0; at < hostCalls.Count; at++)
        {
            var next = new CilInstructionLabel();
            il.Add(CilOpCodes.Ldarg_0);
            il.Add(
                CilOpCodes.Ldc_I8, form.Selecting(hostCalls[at].Named, parameters, emission.Description.Set));
            il.Add(CilOpCodes.Bne_Un, next);
            AddCall(il, staged, hostCalls[at], sides[at]);
            il.Add(CilOpCodes.Ret);
            next.Instruction = il.Add(CilOpCodes.Nop);
        }

        il.Add(CilOpCodes.Ldnull);
        il.Add(CilOpCodes.Throw);
        il.OptimizeMacros();

        return new HelpingHands(target, module).Lend(serves);
    }
}
