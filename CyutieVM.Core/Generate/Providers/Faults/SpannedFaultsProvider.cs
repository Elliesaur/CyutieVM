using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Providers.Faults;

/// <summary>
///     Numbers the faults in an order that puts the ones below a fault behind it. A receiver accepts a span.
/// </summary>
internal abstract class SpannedFaultsProvider : SentinelProvider
{
    private const string OrderOrigin = "order-origin";

    private const string OrderStep = "order-step";

    protected const string SpanAt = "span-at";

    private const int LeastSpanBit = 32;

    private const int SpanBitSpan = 8;

    private const int LeastOrigin = 1;

    private const int OriginSpan = 64;

    private const int StepSpan = 4;

    public override string Carrier => "a-sentinel-the-answer-carries";

    protected override string AcceptedBy => "a-span-of-the-chosen-order";

    public override long GetCarrier(int name, FormParameters parameters)
    {
        ReachableFaults.ChainsOf(parameters).AssertName(name, "the fault raised");

        return parameters.Number(SentinelPattern) | Positioned(name, parameters);
    }

    public override long Accepting(MeaningOp receiver, FormParameters parameters)
    {
        var accepted = ReachableFaults.Accepted(receiver, Form);
        var step = parameters.Number(OrderStep);
        var opens = accepted == FaultChains.Everything
            ? parameters.Number(OrderOrigin)
            : Positioned(accepted, parameters);

        var reaches = step * (accepted == FaultChains.Everything
            ? ReachableFaults.ChainsOf(parameters).Count
            : parameters.Number(Below(accepted)));

        return opens | (reaches << (int)parameters.Number(SpanAt));
    }

    public override bool Accepts(int name, MeaningOp receiver, FormParameters parameters)
    {
        return Spans(GetCarrier(name, parameters) & Under(parameters.Number(SentinelAt)), receiver, parameters);
    }
    protected override FormParameters Numbered(FormParameters parameters, FaultChains chains, WordStream words)
    {
        var (index, extent) = chains.Preorder(words);
        parameters = parameters
            .WithNumber(OrderOrigin, LeastOrigin + (long)(words.Next() % OriginSpan))
            .WithNumber(OrderStep, 1 + 2 * (long)(words.Next() % StepSpan))
            .WithNumber(SpanAt, LeastSpanBit + (long)(words.Next() % SpanBitSpan));

        for (var name = 0; name < chains.Count; name++)
            parameters = parameters
                .WithNumber(At(name), index[name])
                .WithNumber(Below(name), extent[name]);

        return parameters;
    }

    protected override void WriteAcceptance(
        IEngineTarget target, ApiMethod accepts, FormParameters parameters)
    {
        var (raised, accepted) = target.Begin(accepts);
        var at = parameters.Number(SpanAt);
        var position = WritePlace(target, raised, parameters);
        var opens = WordMasks.Both(target, accepted, target.Constant(Word, Under(at)));
        var reaches = target.Compute(
            MeaningEffect.ShiftRight, Word, [accepted, target.Constant(Word, at)]);

        target.Return(
            WordMasks.AtMost(
                target,
                target.Compute(MeaningEffect.Subtract, Word, [position, opens]),
                target.Compute(
                    MeaningEffect.Subtract, Word, [reaches, target.Constant(Word, 1)])));

        target.End();
    }

    /// <summary>Writes the place in the order that a carrier stands for.</summary>
    protected virtual MeaningValue WritePlace(IEngineTarget target, MeaningValue carrier, FormParameters parameters)
    {
        return WordMasks.Both(target, carrier, target.Constant(Word, Under(parameters.Number(SentinelAt))));
    }

    protected bool Spans(long position, MeaningOp receiver, FormParameters parameters)
    {
        var accepting = Accepting(receiver, parameters);
        var at = (int)parameters.Number(SpanAt);
        var distance = unchecked(position - (accepting & Under(at)));
        var reaches = (long)((ulong)accepting >> at);

        return distance >= 0 && unchecked(reaches - 1 - distance) >= 0;
    }

    private static long Positioned(int name, FormParameters parameters)
    {
        return parameters.Number(OrderOrigin) + parameters.Number(OrderStep) * parameters.Number(At(name));
    }

    private static string At(int name)
    {
        return $"name-{name}-at";
    }

    private static string Below(int name)
    {
        return $"name-{name}-below";
    }
}
