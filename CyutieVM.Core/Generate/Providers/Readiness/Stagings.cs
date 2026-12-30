using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Emit.Host;
using CyutieVM.Core.Generate.Forms.Routines;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Requirements;
using CyutieVM.Core.Vm.Crypto;

namespace CyutieVM.Core.Generate.Providers.Readiness;

internal static class Stagings
{
    public const string StagesRegions = "stages-regions";

    public const string DerivesWords = "derives-words";

    public const string RecoversOperations = "recovers-operations";

    public const string StagedContent = "what-is-staged";

    /// <summary>The condition each staged part waits on.</summary>
    public const string PartCondition = "each-condition";

    /// <summary>The order in which the parts become usable.</summary>
    public const string Order = "the-order";

    public const string StagedParts = "staged-parts";

    public const string DerivationDomain = "derivation-domain";

    public const string DerivationOrdinal = "derivation-ordinal";

    public const string StagesRoutine = "readinessStages";

    public const string UsableRoutine = "readinessUsable";

    public const string BindsRoutine = "readinessBinds";

    /// <summary>Marks a location that has no key yet.</summary>
    public const long NoKey = 0;

    /// <summary>The number of bits in a value. A rotation wraps around it.</summary>
    public const int Places = 64;

    /// <summary>The fewest parts a form stages. A check needs more than a pair to read.</summary>
    public const int LeastParts = 8;

    /// <summary>The maximum length of a run of either kind. Longer runs are more than a check walks.</summary>
    public const int MostRuns = 256;

    public const int WordBytes = 8;

    public static IReadOnlyList<string> Family { get; } = [StagesRoutine, UsableRoutine, BindsRoutine];

    public static MeaningType Word => WordMasks.Word;

    /// <summary>Gets the type of a shift count in the width the host uses.</summary>
    public static MeaningType Count { get; } = new(32, false, false, false);

    /// <summary>Masks bytes under a key by adding the keystream to them.</summary>
    public static IReadOnlyList<byte> Masked(IReadOnlyList<byte> payload, ulong key)
    {
        if (payload.Count == 0) return [];

        var stream = SecretDerivation.Expand(BitConverter.GetBytes(key), [], payload.Count);
        var masked = new byte[payload.Count];
        for (var at = 0; at < masked.Length; at++) masked[at] = unchecked((byte)(payload[at] + stream[at]));

        return masked;
    }

    /// <summary>Opens masked bytes by subtracting the keystream of their key.</summary>
    public static IReadOnlyList<byte> Opened(IReadOnlyList<byte> carried, ulong key)
    {
        if (carried.Count == 0) return [];

        var stream = SecretDerivation.Expand(BitConverter.GetBytes(key), [], carried.Count);
        var opened = new byte[carried.Count];
        for (var at = 0; at < opened.Length; at++) opened[at] = unchecked((byte)(carried[at] - stream[at]));

        return opened;
    }

    /// <summary>Returns the bytes a key is derived from in the layout the binding's callee reads.</summary>
    public static byte[] Candidate(string candidate, ulong salt)
    {
        var message = new byte[(candidate.Length * 2) + WordBytes];
        for (var at = 0; at < candidate.Length; at++)
        {
            message[at * 2] = (byte)candidate[at];
            message[(at * 2) + 1] = (byte)(candidate[at] >> WordBytes);
        }

        for (var place = 0; place < WordBytes; place++)
            message[(candidate.Length * 2) + place] = (byte)(salt >> (place * WordBytes));

        return message;
    }

    public static ulong Bound(byte[] derived, int part)
    {
        if (part < 0) throw new ArgumentOutOfRangeException(nameof(part), part, "A part is counted from zero.");

        return BitConverter.ToUInt64(
            SecretDerivation.Expand(derived, BitConverter.GetBytes((ulong)part), WordBytes), 0) | 1UL;
    }

    public static void AssertBound(IReadOnlyList<ulong> bound, int parts, string form)
    {
        if (bound.Count == parts) return;

        throw new EmissionException(
            $"The Readiness form '{form}' stages {parts} parts and is given {bound.Count} bound keys. A part with no "
            + "bound key has the value that is no key.");
    }

    public static ulong RotateLeft(ulong value, long by)
    {
        AssertRotation(by);

        return (value << (int)by) | (value >> (int)(Places - by));
    }

    public static MeaningValue WriteRotateLeft(IEngineTarget target, MeaningValue value, long by)
    {
        AssertRotation(by);

        return WordMasks.Either(
            target,
            target.Compute(MeaningEffect.ShiftLeft, Word, [value, target.Constant(Count, by)]),
            target.Compute(MeaningEffect.ShiftRight, Word, [value, target.Constant(Count, Places - by)]));
    }

    /// <summary>
    /// Returns where one part is in a run walked from an origin. The run length must be a power of two.
    /// </summary>
    public static int WalkedTo(int part, int parts, long origin, bool reversed)
    {
        if (parts < 1 || (parts & (parts - 1)) != 0)
            throw new ArgumentOutOfRangeException(
                nameof(parts), parts, "A walked run has a count that is a power of two.");
        if (part < 0 || part >= parts)
            throw new ArgumentOutOfRangeException(
                nameof(part), part, $"A run of {parts} parts has none at this position.");

        var walked = reversed ? parts - 1 - part : part;

        return (int)((walked + origin) & (parts - 1));
    }

    public static IReadOnlyList<ApiMethod> Declared(IEngineTarget target)
    {
        return
        [
            target.DeclareRoutine(StagesRoutine, Word, [Word, MeaningType.Reference]),
            target.DeclareRoutine(UsableRoutine, Word, [Word]),
            target.DeclareRoutine(BindsRoutine, Word, [MeaningType.Reference, Word])
        ];
    }

    public static ApiMethod Cipher(IEngineTarget target)
    {
        return AlgorithmPrimitives.Declare(target, AlgorithmPrimitives.KeyedMask);
    }

    public static ApiMethod Derivation(IEngineTarget target)
    {
        return AlgorithmPrimitives.Declare(target, AlgorithmPrimitives.DerivedKey);
    }

    public static ApiMethod Derived(EngineBuild build)
    {
        return build.ApiOf(Requirement.Seed).EntryFor(DerivesWords);
    }

    public static MeaningValue WriteStaging(
        IReadOnlyList<ApiMethod> stages, MeaningOp ready, IEngineTarget target, string form)
    {
        if (ready.Effect is not MeaningEffect.Ready)
            throw new EmissionException(
                $"The Readiness form '{form}' received a staging request from an operation of {ready.Effect}.");

        AssertFamily(stages.Count, Family.Count, form, StagesRegions);

        return ready.Operands.Count switch
        {
            1 when !ready.Operands[0].Type.IsReference =>
                GetResult(target, stages[ReadinessRoutines.IsReady], ready, form),
            2 when !ready.Operands[0].Type.IsReference && ready.Operands[1].Type.IsReference =>
                GetResult(target, stages[ReadinessRoutines.Prepare], ready, form),
            2 when ready.Operands[0].Type.IsReference && !ready.Operands[1].Type.IsReference =>
                GetResult(target, stages[ReadinessRoutines.Bind], ready, form),
            _ => throw new EmissionException(
                $"The Readiness form '{form}' received a staging request over {ready.Operands.Count} values. One value "
                + "tests whether a part is usable, a part and its material make it usable and a candidate from the "
                + "host with a part gives that part a key.")
        };
    }

    /// <summary>
    /// Returns a chosen run no shorter than the build needs. Rejects a need wider than the form supports.
    /// </summary>
    public static long RunAbove(int needed, int least, long chosen, string form, string what)
    {
        var floor = Math.Max(least, needed);

        return floor <= MostRuns
            ? Math.Min(floor + chosen, MostRuns)
            : throw new FormCompositionException(
                $"The Readiness form '{form}' declares {floor} {what} for a build needing {needed} but a run has at "
                + $"most {MostRuns}.");
    }

    /// <summary>
    /// Returns a chosen power of two no smaller than the build needs. Rejects a need wider than the form supports.
    /// </summary>
    public static long PowerAbove(int needed, int leastBits, int wider, string form, string what)
    {
        var count = 1L << leastBits;
        while (count < needed) count <<= 1;

        for (var widened = 0; widened < wider && count << 1 <= MostRuns; widened++) count <<= 1;

        return count <= MostRuns
            ? count
            : throw new FormCompositionException(
                $"The Readiness form '{form}' declares {count} {what} for a build needing {needed} but a run has at "
                + $"most {MostRuns}.");
    }

    private static MeaningValue GetResult(
        IEngineTarget target, ApiMethod routine, MeaningOp requested, string form)
    {
        return target.Call(routine, requested.Operands)
               ?? throw new EmissionException(
                   $"The Readiness form '{form}' reads what {routine} declares and it returned nothing.");
    }

    private static void AssertFamily(int stated, int expected, string form, string capability)
    {
        if (stated == expected) return;

        throw new EmissionException(
            $"The Readiness form '{form}' reaches '{capability}' through {expected} routines and the engine API "
            + $"exposes {stated}.");
    }

    private static void AssertRotation(long by)
    {
        if (by >= 1 && by < Places) return;

        throw new ArgumentOutOfRangeException(
            nameof(by), by, $"A rotation is at least one bit and fewer than {Places}.");
    }
}
