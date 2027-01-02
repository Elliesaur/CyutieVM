using CyutieVM.Core.EGraph;
using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Providers.Masking;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Providers.Control;

/// <summary>
///     A Control form that keeps the next operation in a location of the store and reads it out of a wrapped name.
/// </summary>
internal abstract partial class StoreJumpProvider : IControlForm
{
    private const string MaskPlacement = "as-a-mask-over-both-positions";
    private const string InStore = "in-the-store";

    private const string NextRole = "next-role";

    private const int LeastRoles = 1;

    protected static readonly MeaningType Word = Redirections.Word;

    public Requirement Requirement => Requirement.Control;

    public abstract string Form { get; }

    public IReadOnlyCollection<string> Capabilities { get; } =
        [Redirections.ThreadedPosition, Redirections.Redirectable, Redirections.KeyRun, Redirections.OpensKeys];

    /// <inheritdoc />
    public bool EmitsPerSlot => true;

    public IReadOnlyCollection<ENodeOp> PricedOperations { get; } = [];

    public virtual IReadOnlyList<FormNeed> Requires { get; } =
    [
        new FormNeed(Requirement.Store, Redirections.OwnValueRun),
        new FormNeed(Requirement.Seed, MaskingSites.DerivesWords)
    ];

    /// <summary>Gets this form's word for how a name is wrapped.</summary>
    protected abstract string Wrapped { get; }

    protected abstract ulong Domain { get; }

    public FormChoice Choose(ulong seed, FormDescription chosenSoFar)
    {
        var held = chosenSoFar.Of(Requirement.Store).Parameters;
        var roles = FormCatalog.StoreOf(chosenSoFar, "a Control form").Roles(held);
        if (roles < LeastRoles)
            throw new FormCompositionException(
                $"The chosen Store form has {roles} locations in which a form above keeps its own values but this form "
                + $"holds the next operation in {LeastRoles}.");

        var words = new WordStream(seed, Domain);

        var parameters = FormParameters.None
            .WithChoice(Redirections.DestinationNamed, Wrapped)
            .WithChoice(Redirections.ConditionReaches, MaskPlacement)
            .WithChoice(Redirections.NextLocation, InStore)
            .WithNumber(NextRole, (long)(words.Next() % (ulong)roles))
            .WithNumber(Redirections.ConditionBit, (long)(words.Next() % Redirections.ConditionBits))
            .WithNumber(Redirections.RoleCount, roles);

        parameters = Extended(parameters, words);
        foreach (var capability in Capabilities) parameters = parameters.Publishing(capability);

        return new FormChoice(Requirement, Form, parameters) { EmitsPerSlot = EmitsPerSlot };
    }

    public void WriteStart(
        ApiMethod starts, long destination, ControlKeys keys, IEngineTarget target, FormParameters parameters)
    {
        Redirections.AssertDestination(destination, Form);

        target.Call(starts, [target.Constant(Word, Opened(destination, keys))]);
    }

    public void WriteGoTo(
        ApiMethod goes,
        long from,
        long destination,
        ControlKeys keys,
        IEngineTarget target,
        FormParameters parameters)
    {
        Redirections.AssertDestination(from, Form);
        Redirections.AssertDestination(destination, Form);

        target.Call(goes, [target.Constant(Word, Named(from, destination, keys))]);
    }

    public void WriteGoToWhen(
        ApiMethod goesWhen,
        MeaningValue condition,
        long from,
        long destination,
        ControlKeys keys,
        IEngineTarget target,
        FormParameters parameters)
    {
        Redirections.AssertCondition(condition, Form);
        Redirections.AssertDestination(from, Form);
        Redirections.AssertDestination(destination, Form);

        target.Call(goesWhen, [condition, target.Constant(Word, Named(from, destination, keys))]);
    }

    /// <summary>Adds what this form chooses on top.</summary>
    protected virtual FormParameters Extended(FormParameters parameters, WordStream words)
    {
        return parameters;
    }

    /// <summary>Returns the name under which control starts at an operation.</summary>
    protected abstract long Opened(long destination, ControlKeys keys);

    /// <summary>Returns the name of an operation for a redirection from another one.</summary>
    protected abstract long Named(long from, long destination, ControlKeys keys);
}
