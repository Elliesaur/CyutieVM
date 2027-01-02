using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Generate.Emit.Memory;
using CyutieVM.Core.Generate.Forms.Routines;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Providers.Readiness;
using CyutieVM.Core.Generate.Requirements;
using CyutieVM.Core.Vm.Crypto;

namespace CyutieVM.Core.Generate.Emit.Keys;

/// <summary>Stages the numbers sealed by a build's secret and names the two entries that unseal them.</summary>
internal static class StagedKeyBytes
{
    /// <summary>The entry that stages every sealed part.</summary>
    public const string Unlocks = "unseals-numbers";

    /// <summary>The entry that reads one unmasked number by its byte offset.</summary>
    public const string Reads = "unsealed-number";

    /// <summary>Returns one part for each sealed program in the order the build named them.</summary>
    public static IReadOnlyList<StagedPartInfo> Of(
        LockedPrograms sealedPrograms,
        IReadOnlyList<MeaningProgram> programs,
        IReadOnlySet<int> executed,
        SealedTexts texts)
    {
        if (sealedPrograms.Programs.Count == 0) return [];

        Dictionary<int, MeaningProgram> lifted = [];
        foreach (var program in programs) lifted[program.Id] = program;

        List<StagedPartInfo> parts = [];
        for (var part = 0; part < sealedPrograms.Programs.Count; part++)
        {
            var position = sealedPrograms.Programs[part];
            if (!lifted.TryGetValue(position, out var program))
                throw new NotSupportedException(
                    $"This build's secret seals program {position} that the lift did not declare. The method it guards "
                    + "would run outside the engine and outside the seal.");

            IReadOnlyList<long> numbers = executed.Contains(position)
                ? [.. program.Numbers(), RecordKey(sealedPrograms, program)]
                : program.Numbers();

            parts.Add(new StagedPartInfo
            {
                Part = part, Program = position, Numbers = numbers, Cells = texts.LockedCells(position)
            });
        }

        return parts;
    }

    /// <summary>
    /// Returns the key for a sealed program's records. It depends on the secret and on no number of the program.
    /// </summary>
    public static long RecordKey(LockedPrograms sealedPrograms, MeaningProgram program)
    {
        var numbers = program.Numbers();
        for (var chosen = 0;; chosen++)
        {
            var hashed = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(
                $"{sealedPrograms.Secret}\u0000records\u0000{program.Id}\u0000{chosen}"));
            var key = System.Buffers.Binary.BinaryPrimitives.ReadInt64LittleEndian(hashed);
            if (key != 0 && !numbers.Contains(key)) return key;
        }
    }

    public static void SupplyTo(IlTarget target, EngineBuild build, EngineEmission emission)
    {
        if (emission.LockedPrograms.Programs.Count == 0) return;

        var texts = new SealedTexts(
            emission.Seed, emission.Literals, emission.Runs, emission.Programs, emission.LockedPrograms);
        var parts = Of(emission.LockedPrograms, emission.Programs, emission.Executed, texts);
        if (parts.Count == 0) return;

        var description = build.Description;
        if (!description.Set.Needs(Requirement.Readiness))
            throw new NotSupportedException(
                "This build's secret seals programs but the engine has no Readiness form. Nothing stages what the "
                + "secret seals.");

        var chosen = description.Of(Requirement.Readiness);
        var form = FormCatalog.ProviderOf(chosen) as IReadinessForm
                   ?? throw new EmissionException(
                       $"The Readiness form '{chosen.Form}' does not serve Readiness and stages nothing.");

        var staged = form.Staged(chosen.Parameters);
        if (parts.Count > Math.Min(emission.Guarded, staged))
            throw new NotSupportedException(
                $"This build's secret seals {parts.Count} programs, a binding gives {emission.Guarded} parts a key and "
                + $"the chosen Readiness form stages {staged}. A sealed program would wait on a key no candidate "
                + "gives.");

        var words = SeedWords.Recovered(description, emission.Seed);
        var bound = Bound(
            words, chosen.Parameters, emission.LockedPrograms.Secret, emission.Guarded, emission.WorkFactor, staged);
        List<int> route = [.. form.Order(chosen.Parameters).Where(part => part < parts.Count)];
        var keys = form.KeysAlong(route, bound, words, chosen.Parameters);

        var module = target.Holder.DeclaringModule
                     ?? throw new EmissionException("This target's holder belongs to no module.");

        var held = new FieldDefinition(
            target.NextName(),
            FieldAttributes.Private | FieldAttributes.Static,
            module.CorLibTypeFactory.Byte.MakeSzArrayType());

        target.Holder.Fields.Add(held);

        var family = build.Api(Requirement.Readiness).EntriesFor(Stagings.StagesRegions);
        var stages = target.Expose(family[ReadinessRoutines.Prepare]);
        var gate = EngineSpinLock.Declare(target);
        target.Supply(
            Unlocks,
            Unlocking(target, module, held, gate, stages, parts, route, keys, form, chosen.Parameters));
        target.Supply(Reads, Reading(target, module, held, gate));
    }

    public static ApiMethod DeclareUnlocks(IEngineTarget target)
    {
        if (target is MeaningTarget level) level.Expects(Unlocks);

        return target.DeclareHostCall(Unlocks, WordMasks.Word, []);
    }

    public static ApiMethod DeclareReader(IEngineTarget target)
    {
        if (target is MeaningTarget level) level.Expects(Reads);

        return target.DeclareHostCall(Reads, WordMasks.Word, [WordMasks.Word]);
    }

    private static ulong[] Bound(
        SeedWords words, FormParameters parameters, string secret, int guarded, int rounds, int parts)
    {
        var salt = words.Of(
            unchecked((ulong)parameters.Number(Stagings.DerivationDomain)),
            (int)parameters.Number(Stagings.DerivationOrdinal));

        var derived = SecretDerivation.Derive(Stagings.Candidate(secret, salt), [], rounds);
        var bound = new ulong[parts];
        for (var part = 0; part < Math.Min(guarded, parts); part++) bound[part] = Stagings.Bound(derived, part);

        return bound;
    }

    private static byte[] KeyBytes(IReadOnlyList<long> numbers)
    {
        var material = new byte[numbers.Count * Stagings.WordBytes];
        for (var at = 0; at < numbers.Count; at++)
            BitConverter.GetBytes(numbers[at]).CopyTo(material, at * Stagings.WordBytes);

        return material;
    }

    private static MethodDefinition Unlocking(
        IlTarget target,
        ModuleDefinition module,
        FieldDefinition held,
        EngineSpinLock gate,
        MethodDefinition stages,
        IReadOnlyList<StagedPartInfo> parts,
        IReadOnlyList<int> route,
        IReadOnlyList<ulong> keys,
        IReadinessForm form,
        FormParameters parameters)
    {
        var bytes = module.CorLibTypeFactory.Byte;
        var side = new MethodDefinition(
            target.NextName(), EngineAccess.Member, MethodSignature.CreateStatic(module.CorLibTypeFactory.UInt64));

        target.Holder.Methods.Add(side);

        var body = new CilMethodBody { InitializeLocals = true };
        side.CilMethodBody = body;
        var all = new CilLocalVariable(bytes.MakeSzArrayType());
        var run = new CilLocalVariable(bytes.MakeSzArrayType());
        body.LocalVariables.Add(all);
        body.LocalVariables.Add(run);

        var at = new int[parts.Count];
        var total = 0;
        foreach (var part in parts)
        {
            at[part.Part] = total;
            total += part.Words.Count * Stagings.WordBytes;
        }

        var il = body.Instructions;
        var none = new CilInstructionLabel();

        il.Add(CilOpCodes.Call, gate.Enters);
        il.Add(CilOpCodes.Ldc_I4, total);
        il.Add(CilOpCodes.Newarr, bytes.ToTypeDefOrRef());
        il.Add(CilOpCodes.Stloc, all);
        IReadOnlyList<byte> opened = [];
        for (var step = 0; step < route.Count; step++)
        {
            var part = parts[route[step]];
            var key = form.KeyBehind(keys[step], opened, step == 0 ? 0 : route[step - 1], parameters);
            opened = KeyBytes(part.Words);
            var staged = form.Stage(opened, key);
            WriteArray(il, bytes, staged);
            il.Add(CilOpCodes.Stloc, run);

            il.Add(CilOpCodes.Ldc_I8, (long)part.Part);
            il.Add(CilOpCodes.Ldloc, run);
            il.Add(CilOpCodes.Call, stages);
            il.Add(CilOpCodes.Brfalse, none);

            il.Add(CilOpCodes.Ldloc, run);
            il.Add(CilOpCodes.Ldc_I4_0);
            il.Add(CilOpCodes.Ldloc, all);
            il.Add(CilOpCodes.Ldc_I4, at[part.Part]);
            il.Add(CilOpCodes.Ldc_I4, staged.Count);
            RunWriting.CopyStretch(body, module, bytes);
        }

        il.Add(CilOpCodes.Ldloc, all);
        il.Add(CilOpCodes.Stsfld, held);
        il.Add(CilOpCodes.Ldc_I8, -1L);
        il.Add(CilOpCodes.Ret);
        none.Instruction = il.Add(CilOpCodes.Call, gate.Exits);
        il.Add(CilOpCodes.Ldc_I8, 0L);
        il.Add(CilOpCodes.Ret);
        il.OptimizeMacros();

        return side;
    }

    private static MethodDefinition Reading(
        IlTarget target, ModuleDefinition module, FieldDefinition held, EngineSpinLock gate)
    {
        var word = module.CorLibTypeFactory.UInt64;
        var side = new MethodDefinition(
            target.NextName(), EngineAccess.Member, MethodSignature.CreateStatic(word, [word]));

        target.Holder.Methods.Add(side);

        var body = new CilMethodBody { InitializeLocals = true };
        side.CilMethodBody = body;
        var read = new CilLocalVariable(word);
        body.LocalVariables.Add(read);

        var il = body.Instructions;
        var kept = new CilInstructionLabel();
        il.Add(CilOpCodes.Ldsfld, held);
        il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Conv_I4);
        RunWriting.ReadWord(body, module);
        il.Add(CilOpCodes.Stloc, read);

        il.Add(CilOpCodes.Ldarg_0);
        il.Add(CilOpCodes.Ldc_I8, (long)Stagings.WordBytes);
        il.Add(CilOpCodes.Add);
        il.Add(CilOpCodes.Ldsfld, held);
        il.Add(CilOpCodes.Ldlen);
        il.Add(CilOpCodes.Conv_U8);
        il.Add(CilOpCodes.Blt_Un, kept);
        il.Add(CilOpCodes.Ldnull);
        il.Add(CilOpCodes.Stsfld, held);
        il.Add(CilOpCodes.Call, gate.Exits);

        kept.Instruction = il.Add(CilOpCodes.Ldloc, read);
        il.Add(CilOpCodes.Ret);
        il.OptimizeMacros();

        return side;
    }

    private static void WriteArray(CilInstructionCollection il, TypeSignature bytes, IReadOnlyList<byte> staged)
    {
        il.Add(CilOpCodes.Ldc_I4, staged.Count);
        il.Add(CilOpCodes.Newarr, bytes.ToTypeDefOrRef());
        for (var at = 0; at < staged.Count; at++)
        {
            il.Add(CilOpCodes.Dup);
            il.Add(CilOpCodes.Ldc_I4, at);
            il.Add(CilOpCodes.Ldc_I4, (int)staged[at]);
            il.Add(CilOpCodes.Stelem_I1);
        }
    }
}
