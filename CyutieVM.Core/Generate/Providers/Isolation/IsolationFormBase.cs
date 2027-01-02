using CyutieVM.Core.EGraph;
using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Providers.Isolation;

/// <summary>Provides everything both Isolation forms share except how an entry claims its block.</summary>
internal abstract class IsolationFormBase : IIsolationForm
{
    private const string Claimed = "claimed";

    private const string Ordered = "block-order";

    private const ulong Domain = 0x49_53_4F_4C_41_54_45_44UL;

    public Requirement Requirement => Requirement.Isolation;

    public abstract string Form { get; }

    public IReadOnlyCollection<string> Capabilities { get; } = [];

    /// <inheritdoc />
    public bool EmitsPerSlot => false;

    public IReadOnlyCollection<ENodeOp> PricedOperations { get; } = [];

    public IReadOnlyList<FormNeed> Requires { get; } = [];

    protected abstract BlockClaim Claim { get; }

    protected virtual BlockWords Words => BlockWords.Plain;

    /// <summary>Gets the name under which this form's claim is recorded in a description.</summary>
    protected abstract string Recorded { get; }

    public FormChoice Choose(ulong seed, FormDescription chosenSoFar)
    {
        var words = new WordStream(seed, Domain);
        var parameters = FormParameters.None
            .WithChoice(Claimed, Recorded)
            .WithNumber(Ordered, unchecked((long)words.Next()));

        return new FormChoice(Requirement, Form, parameters);
    }

    /// <summary>Publishes an empty engine API. The target creates the block once every body is written.</summary>
    public void EmitReader(IEngineTarget target, EngineBuild build, FormParameters parameters)
    {
        build.Publish(Requirement.Isolation, EngineApi.Empty);
    }

    public IsolationShape Shape(FormParameters parameters)
    {
        var recorded = parameters.Choice(Claimed);
        if (!string.Equals(recorded, Recorded, StringComparison.Ordinal))
            throw new FormCompositionException(
                $"The Isolation form '{Form}' claims a block as '{Recorded}' but these parameters record "
                + $"'{recorded}'.");

        return new IsolationShape(Claim, Words, unchecked((ulong)parameters.Number(Ordered)));
    }
}
