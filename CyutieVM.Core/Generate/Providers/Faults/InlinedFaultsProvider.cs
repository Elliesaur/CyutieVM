using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Emit.Masked;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Forms.Routines;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Providers.Activation;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Providers.Faults;

/// <summary>
///     Writes the raising and the receiving of a fault where they happen. No routine sees the faults of two places. The
///     carrier is two words from the host to the receiver.
/// </summary>
internal abstract class InlinedFaultsProvider : SpannedFaultsProvider
{
    private const string SealedWith = "host-seal";

    public override void WriteRaise(
        IReadOnlyList<ApiMethod> reachable,
        MeaningValue carrier,
        MeaningValue fault,
        IEngineTarget target,
        FormParameters parameters,
        Func<MeaningValue, MaskedArithmetic?> masks)
    {
        target.Write(ReachableFaults.StateOf(target, SpanBit), fault);
        OpenOf(target, parameters).Write(target, WriteKept(carrier, target, parameters, masks(carrier)));
        FlagOf(target, parameters).Write(target, target.Constant(Word, AllOnes));
    }

    public override MeaningValue WriteInFlight(
        IReadOnlyList<ApiMethod> reachable, IEngineTarget target, FormParameters parameters)
    {
        return OpenOf(target, parameters).ReadApart(target);
    }

    public override MeaningValue WriteLiveInFlight(
        IReadOnlyList<ApiMethod> reachable,
        IEngineTarget target,
        FormParameters parameters,
        Func<MeaningValue, MaskedArithmetic?> masks)
    {
        var seal = HostSeal(parameters);
        var kept = OpenOf(target, parameters).ReadApart(target);
        var given = masks(kept) is { } masked && target.PartsOf(kept) is { } parts
            ? masked.Encode(WriteGiven(masked, parts, target, parameters), new ValueCode((ulong)seal))
            : MaskedWord.Plain(WriteGiven(target, kept, parameters));

        return target.Call(
                   reachable[FaultRoutines.Object],
                   [
                       target.Read(ReachableFaults.StateOf(target, SpanBit)),
                       given.Masked,
                       given.Mask ?? target.Constant(Word, seal)
                   ])
               ?? throw new EmissionException("The host call that names the object of a fault returned none.");
    }

    public override MeaningValue WriteAccepts(
        IReadOnlyList<ApiMethod> reachable,
        MeaningValue accepting,
        MeaningValue carrier,
        IEngineTarget target,
        FormParameters parameters,
        Func<MeaningValue, MaskedArithmetic?> masks)
    {
        if (masks(carrier) is not { } masked || target.PartsOf(carrier) is not { } parts)
            return base.WriteAccepts(reachable, accepting, carrier, target, parameters, masks);

        var at = parameters.Number(SpanAt);

        return WordMasks.Negated(
            target,
            masked.IsWithin(
                WritePlace(masked, parts, target, parameters),
                WordMasks.Both(target, accepting, target.Constant(Word, Under(at))),
                target.Compute(MeaningEffect.ShiftRight, Word, [accepting, target.Constant(Word, at)])));
    }

    public override long HostSeal(FormParameters parameters)
    {
        return parameters.Number(SealedWith);
    }

    public override MeaningValue? WriteCode(IEngineTarget target, FormParameters parameters)
    {
        return OpenOf(target, parameters).WriteNext(target);
    }

    protected override FormParameters Numbered(FormParameters parameters, FaultChains chains, WordStream words)
    {
        return WordMixer.Choose(base.Numbered(parameters, chains, words), words)
            .WithNumber(SealedWith, (long)words.Next());
    }

    protected override IKeptWord DeclareOpen(IEngineTarget target, FormParameters parameters)
    {
        return new RollingWord(target, new WordMixer(parameters), OpenLocation);
    }

    protected override MeaningValue WriteForHost(IEngineTarget target, MeaningValue carrier, FormParameters parameters)
    {
        return target.Compute(
            MeaningEffect.Xor,
            Word,
            [WriteGiven(target, carrier, parameters), target.Constant(Word, HostSeal(parameters))]);
    }

    // Nothing reads the result of an activation that a fault leaves.
    protected override void WritePassed(IEngineTarget target, ActivationAccess access, IKeptWord open)
    {
    }

    /// <summary>Writes the place in the order that a carrier stands for.</summary>
    protected virtual MaskedWord WritePlace(
        MaskedArithmetic masked, MaskedWord carrier, IEngineTarget target, FormParameters parameters)
    {
        return masked.And(
            carrier, MaskedWord.Plain(target.Constant(Word, Under(parameters.Number(SentinelAt)))));
    }

    /// <summary>Writes the carrier that is kept for the one a fault is raised with.</summary>
    protected virtual MeaningValue WriteKept(
        MeaningValue carrier, IEngineTarget target, FormParameters parameters, MaskedArithmetic? masked)
    {
        return carrier;
    }

    /// <summary>Writes the carrier a fault was raised with from the one that is kept.</summary>
    protected virtual MaskedWord WriteGiven(
        MaskedArithmetic masked, MaskedWord kept, IEngineTarget target, FormParameters parameters)
    {
        return kept;
    }

    private static RollingWord OpenOf(IEngineTarget target, FormParameters parameters)
    {
        return RollingWord.Find(target, new WordMixer(parameters), OpenLocation);
    }
}
