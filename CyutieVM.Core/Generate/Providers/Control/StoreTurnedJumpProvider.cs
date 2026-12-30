using CyutieVM.Core.EGraph;
using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Providers.Masking;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Providers.Control;

/// <summary>
/// Keeps the next operation in a location of the store and redirects it by a rotated value keyed by the position.
/// </summary>
internal sealed partial class StoreTurnedJumpProvider : IControlForm
{
    public const string Name = "next-in-store-by-turned-word";

    private const string RotatedValue = "as-a-word-turned-and-keyed-by-the-position";
    private const string MaskPlacement = "as-a-mask-over-both-positions";
    private const string InStore = "in-the-store";

    private const string RotationPurpose = "turn";

    private const string KeyStride = "key-stride";

    private const string KeyOrigin = "key-origin";

    private const string EntryKey = "entry-key";

    private const string NextRole = "next-role";

    private const string OpensRoutine = "opensAtATurnedWord";
    private const string FoldsRoutine = "turnsBackAKeyedWord";
    private const string ChoosesRoutine = "keepsOnePosition";

    private const string EncodingPurpose = "spelling";

    private const int LeastRotation = 5;

    private const ulong RotationSpan = 53;

    private const int LeastRoles = 1;

    private const ulong Domain = 0x54_55_52_4E_45_44_57_44UL;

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
                + $"holds the next operation in {LeastRoles}.");

        var words = new WordStream(seed, Domain);

        var parameters = FormParameters.None
            .WithChoice(Redirections.DestinationNamed, RotatedValue)
            .WithChoice(Redirections.ConditionReaches, MaskPlacement)
            .WithChoice(Redirections.NextLocation, InStore)
            .WithNumber(NextRole, (long)(words.Next() % (ulong)roles))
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

    private static int Rotation(ControlKeys keys)
    {
        return LeastRotation + (int)(keys.Word(RotationPurpose) % RotationSpan);
    }

    private static ulong Stride(ControlKeys keys)
    {
        return keys.Cut(KeyStride) | 1UL;
    }

    private static ulong Origin(ControlKeys keys)
    {
        return keys.Cut(KeyOrigin);
    }

    private static ulong Entry(ControlKeys keys)
    {
        return keys.Cut(EntryKey);
    }

    private static ulong RotateLeft(ulong word, int turn)
    {
        return (word << turn) | (word >> (Redirections.ConditionBits - turn));
    }

    private static ulong Key(long from, ControlKeys keys)
    {
        return unchecked((ulong)from * Stride(keys) + Origin(keys));
    }

    private static long Opened(long destination, ControlKeys keys)
    {
        return unchecked((long)RotateLeft((ulong)destination ^ Entry(keys) ^ keys.Key(), Rotation(keys)));
    }

    private static long Named(long from, long destination, ControlKeys keys)
    {
        return unchecked((long)RotateLeft((ulong)destination ^ Key(from, keys) ^ keys.Key(), Rotation(keys)));
    }
}
