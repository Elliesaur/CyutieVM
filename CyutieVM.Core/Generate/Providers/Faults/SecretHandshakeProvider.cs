using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Emit.Masked;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Requirements;
using CyutieVM.Core.Protection.Mba;

namespace CyutieVM.Core.Generate.Providers.Faults;

/// <summary>
///     Gives a fault another number each time it is raised. A receiver multiplies it and only then sees in the low bits
///     whether it is one of its own.
/// </summary>
internal sealed class SecretHandshakeProvider : InlinedFaultsProvider
{
    public const string Name = "secret-handshake";

    private const string Factor = "handshake-factor";

    /// <summary>The bits that say which fault it is. The ones above are drawn when it is raised.</summary>
    private const int MeantBits = 24;

    private const string DrawnLocation = "handshakesDrawn";

    public override string Form => Name;

    public override string Carrier => "a-number-drawn-for-each-fault";

    protected override ulong Domain => 0x48_41_4E_44_53_48_4B_45UL;

    public override long GetCarrier(int name, FormParameters parameters)
    {
        return unchecked((base.GetCarrier(name, parameters) & Under(MeantBits)) * parameters.Number(Factor));
    }

    public override bool Accepts(int name, MeaningOp receiver, FormParameters parameters)
    {
        return Spans(MeantBy(GetCarrier(name, parameters), parameters), receiver, parameters);
    }

    protected override FormParameters Numbered(FormParameters parameters, FaultChains chains, WordStream words)
    {
        return base.Numbered(parameters, chains, words)
            .WithNumber(Factor, (long)(words.Next() | 1UL));
    }

    protected override IKeptWord DeclareOpen(IEngineTarget target, FormParameters parameters)
    {
        target.DeclareState(DrawnLocation, Word);

        return base.DeclareOpen(target, parameters);
    }

    // A fault that is thrown again comes with the number it had and gets a new one. The place of the stack differs from
    // run to run.
    protected override MeaningValue WriteKept(
        MeaningValue carrier, IEngineTarget target, FormParameters parameters, MaskedArithmetic? masked)
    {
        var state = ReachableFaults.StateOf(target, DrawnLocation);
        var drawn = new WordMixer(parameters).WriteMix(target, target.Read(state), target.FrameWord());
        target.Write(state, drawn);
        var above = target.Compute(
            MeaningEffect.Multiply,
            Word,
            [
                target.Compute(MeaningEffect.ShiftLeft, Word, [drawn, target.Constant(Word, MeantBits)]),
                target.Constant(Word, parameters.Number(Factor))
            ]);
        if (masked is null || target.PartsOf(carrier) is not { } parts) return WordMasks.Sum(target, carrier, above);

        var kept = masked.Add(parts, above);

        return target.Split(kept.Masked, kept.Mask!, kept.Code);
    }

    protected override MaskedWord WritePlace(
        MaskedArithmetic masked, MaskedWord carrier, IEngineTarget target, FormParameters parameters)
    {
        var inverse = (long)ZMod64.Inverse((ulong)parameters.Number(Factor));

        return masked.And(
            masked.Multiply(carrier, target.Constant(Word, inverse)),
            MaskedWord.Plain(target.Constant(Word, Under(MeantBits))));
    }

    protected override MaskedWord WriteGiven(
        MaskedArithmetic masked, MaskedWord kept, IEngineTarget target, FormParameters parameters)
    {
        return masked.Multiply(
            WritePlace(masked, kept, target, parameters), target.Constant(Word, parameters.Number(Factor)));
    }

    protected override MeaningValue WriteGiven(IEngineTarget target, MeaningValue carrier, FormParameters parameters)
    {
        return target.Compute(
            MeaningEffect.Multiply,
            Word,
            [WriteMeant(target, carrier, parameters), target.Constant(Word, parameters.Number(Factor))]);
    }

    protected override MeaningValue WritePlace(IEngineTarget target, MeaningValue carrier, FormParameters parameters)
    {
        return WriteMeant(target, carrier, parameters);
    }

    private static long MeantBy(long carrier, FormParameters parameters)
    {
        return unchecked(carrier * (long)ZMod64.Inverse((ulong)parameters.Number(Factor))) & Under(MeantBits);
    }

    private static MeaningValue WriteMeant(IEngineTarget target, MeaningValue carrier, FormParameters parameters)
    {
        var inverse = (long)ZMod64.Inverse((ulong)parameters.Number(Factor));

        return WordMasks.Both(
            target,
            target.Compute(MeaningEffect.Multiply, Word, [carrier, target.Constant(Word, inverse)]),
            target.Constant(Word, Under(MeantBits)));
    }
}
