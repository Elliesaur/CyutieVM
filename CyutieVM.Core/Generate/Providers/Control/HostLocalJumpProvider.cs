using CyutieVM.Core.EGraph;
using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Providers.Masking;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Providers.Control;

/// <summary>
/// Keeps the next operation in its own location and redirects it with a value computed from the position.
/// </summary>
internal sealed partial class HostLocalJumpProvider : IControlForm
{
    public const string Name = "next-in-host-local-by-computed-offset";

    private const string ComputedOffset = "as-an-offset-from-the-position";
    private const string HostValue = "through-a-held-word";
    private const string OwnLocation = "in-a-location-of-its-own";

    private const string ArrivalStride = "arrival-stride";

    private const string ArrivalFold = "arrival-fold";

    private const string EntryOrigin = "entry-origin";

    private const string FlagsRole = "flags-role";

    private const string HereLocation = "here";

    private const string OpensRoutine = "opensAtADestination";
    private const string FoldsRoutine = "foldsAnOffset";

    private const string EncodingPurpose = "spelling";

    private const int LeastRoles = 1;

    private const ulong Domain = 0x4F_46_46_53_45_54_45_44UL;

    private static readonly MeaningType Word = Redirections.Word;

    public Requirement Requirement => Requirement.Control;

    public string Form => Name;

    public IReadOnlyCollection<string> Capabilities { get; } =
        [Redirections.ThreadedPosition, Redirections.Redirectable, Redirections.KeyRun, Redirections.OpensKeys];

    /// <inheritdoc />
    public bool EmitsPerSlot => true;

    public IReadOnlyCollection<ENodeOp> PricedOperations { get; } = [];

    public IReadOnlyList<FormNeed> Requires { get; } =
    [
        new FormNeed(Requirement.Store, Redirections.OwnValueRun),
        new FormNeed(Requirement.Seed, MaskingSites.DerivesWords)
    ];

    public FormChoice Choose(ulong seed, FormDescription chosenSoFar)
    {
        var held = chosenSoFar.Of(Requirement.Store).Parameters;
        var roles = FormCatalog.StoreOf(chosenSoFar, "a Control form").Roles(held);
        if (roles < LeastRoles)
            throw new FormCompositionException(
                $"The chosen Store form has {roles} locations in which a form above keeps its own values but this form "
                + $"passes its condition through {LeastRoles}.");

        var words = new WordStream(seed, Domain);

        var parameters = FormParameters.None
            .WithChoice(Redirections.DestinationNamed, ComputedOffset)
            .WithChoice(Redirections.ConditionReaches, HostValue)
            .WithChoice(Redirections.NextLocation, OwnLocation)
            .WithNumber(FlagsRole, (long)(words.Next() % (ulong)roles))
            .WithNumber(Redirections.ConditionBit, (long)(words.Next() % Redirections.ConditionBits))
            .WithNumber(Redirections.RoleCount, roles);

        foreach (var capability in Capabilities) parameters = parameters.Publishing(capability);

        return new FormChoice(Requirement, Form, parameters) { EmitsPerSlot = EmitsPerSlot };
    }

    public void WriteStart(
        ApiMethod starts, long destination, ControlKeys keys, IEngineTarget target, FormParameters parameters)
    {
        Redirections.AssertDestination(destination, Name);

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
        Redirections.AssertDestination(from, Name);
        Redirections.AssertDestination(destination, Name);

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
        Redirections.AssertCondition(condition, Name);
        Redirections.AssertDestination(from, Name);
        Redirections.AssertDestination(destination, Name);

        target.Call(goesWhen, [condition, target.Constant(Word, Named(from, destination, keys))]);
    }

    private static ulong Stride(ControlKeys keys)
    {
        return keys.Cut(ArrivalStride) | 1UL;
    }

    private static ulong Fold(ControlKeys keys)
    {
        return keys.Cut(ArrivalFold);
    }

    private static ulong Origin(ControlKeys keys)
    {
        return keys.Cut(EntryOrigin);
    }

    private static long Opened(long destination, ControlKeys keys)
    {
        return unchecked((long)(((ulong)destination + Origin(keys)) ^ keys.Key()));
    }

    private static long Named(long from, long destination, ControlKeys keys)
    {
        var moved = unchecked((ulong)destination + Fold(keys));
        var stepped = unchecked((ulong)from * Stride(keys));

        return unchecked((long)(moved ^ stepped ^ keys.Key()));
    }
}
