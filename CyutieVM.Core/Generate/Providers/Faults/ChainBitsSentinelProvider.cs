using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Providers.Faults;

/// <summary>
/// Returns a fault as a sentinel containing the bits of its chain. A receiver accepts it if its bit matches them.
/// </summary>
internal sealed class ChainBitsSentinelProvider : SentinelProvider
{
    public const string Name = "sentinel-over-chain-bits";

    private const string BitStep = "bit-step";

    private const string BitOrigin = "bit-origin";

    private const int BitsBelow = 48;

    private static readonly long[] Steps = [1, 5, 7, 11, 13, 17, 19, 23, 25, 29, 31, 35, 37, 41, 43, 47];

    public override string Form => Name;

    public override string Carrier => "a-sentinel-carrying-the-bits-of-its-chain";

    protected override ulong Domain => 0x43_48_42_49_54_53_45_4EUL;

    protected override string AcceptedBy => "the-receiver-bit-meeting-the-carrier";

    public override long GetCarrier(int name, FormParameters parameters)
    {
        ReachableFaults.ChainsOf(parameters).AssertName(name, "the fault raised");

        return parameters.Number(SentinelPattern) | Positioned(name, parameters);
    }

    public override long Accepting(MeaningOp receiver, FormParameters parameters)
    {
        var accepted = ReachableFaults.Accepted(receiver, Name);

        return accepted == FaultChains.Everything ? Under(BitsBelow) : Bit(accepted, parameters);
    }

    public override bool Accepts(int name, MeaningOp receiver, FormParameters parameters)
    {
        return (GetCarrier(name, parameters) & Accepting(receiver, parameters) & Under(BitsBelow)) != 0;
    }

    protected override FormParameters Numbered(FormParameters parameters, FaultChains chains, WordStream words)
    {
        if (chains.Count > BitsBelow)
            throw new FormCompositionException(
                $"The Faults form '{Name}' gives every fault its own bit among {BitsBelow} but this build names "
                + $"{chains.Count} faults.");

        return parameters
            .WithNumber(BitStep, Steps[(int)(words.Next() % (ulong)Steps.Length)])
            .WithNumber(BitOrigin, (long)(words.Next() % BitsBelow));
    }

    protected override void WriteAcceptance(
        IEngineTarget target, ApiMethod accepts, FormParameters parameters)
    {
        var (raised, accepted) = target.Begin(accepts);
        target.Return(
            WordMasks.AnyBitSet(
                target,
                WordMasks.Both(
                    target,
                    WordMasks.Both(target, raised, accepted),
                    target.Constant(Word, Under(BitsBelow)))));

        target.End();
    }

    private static long Positioned(int name, FormParameters parameters)
    {
        var carried = 0L;
        foreach (var named in ReachableFaults.ChainsOf(parameters).Chain(name)) carried |= Bit(named, parameters);

        return carried;
    }

    private static long Bit(int name, FormParameters parameters)
    {
        return 1L << (int)((name * parameters.Number(BitStep) + parameters.Number(BitOrigin)) % BitsBelow);
    }
}
