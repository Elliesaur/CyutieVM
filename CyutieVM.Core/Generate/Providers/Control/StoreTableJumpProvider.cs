using CyutieVM.Core.EGraph;
using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Providers.Masking;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Providers.Control;

/// <summary>
/// Keeps the next operation in a location of the store and redirects it through a chosen table of targets.
/// </summary>
internal sealed partial class StoreTableJumpProvider : IControlForm
{
    public const string Name = "next-in-store-by-target-table";

    private const string TargetTable = "through-a-target-table";
    private const string OperandPlacement = "as-an-operand";
    private const string InStore = "in-the-store";

    private const string TableBits = "table-bits";

    private const string TableStride = "table-stride";

    private const string TableOrigin = "table-origin";

    private const string PositionFold = "position-fold";

    private const string NextRole = "next-role";

    private const string WorkRole = "work-role";

    private const string TargetRun = "targets";

    private const int StrideShift = 5;

    private const int OriginShift = 23;

    private const string TargetRoutine = "laysATarget";
    private const string FillsRoutine = "laysTheTable";
    private const string FoldsRoutine = "foldsADestination";

    private const string EncodingPurpose = "spelling";

    private const int LeastTableBits = 4;

    private const int TableBitSpan = 4;

    private const int LeastRoles = 2;

    private const ulong Domain = 0x54_41_42_4C_45_44_47_4FUL;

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
                $"The chosen Store form has {roles} locations in which a form above keeps its own values. This form "
                + $"keeps the next operation in one and places its table through another and needs {LeastRoles}.");

        var words = new WordStream(seed, Domain);
        var bits = LeastTableBits + (int)(words.Next() % TableBitSpan);
        var next = (int)(words.Next() % (ulong)roles);
        var away = 1UL + words.Next() % (ulong)(roles - 1);
        var work = (int)(((ulong)next + away) % (ulong)roles);

        var parameters = FormParameters.None
            .WithChoice(Redirections.DestinationNamed, TargetTable)
            .WithChoice(Redirections.ConditionReaches, OperandPlacement)
            .WithChoice(Redirections.NextLocation, InStore)
            .WithNumber(TableBits, bits)
            .WithNumber(NextRole, next)
            .WithNumber(WorkRole, work)
            .WithNumber(Redirections.ConditionBit, (long)(words.Next() % Redirections.ConditionBits))
            .WithNumber(Redirections.RoleCount, roles);

        foreach (var capability in Capabilities) parameters = parameters.Publishing(capability);

        return new FormChoice(Requirement, Form, parameters) { EmitsPerSlot = EmitsPerSlot };
    }

    public void WriteStart(
        ApiMethod starts, long destination, ControlKeys keys, IEngineTarget target, FormParameters parameters)
    {
        Redirections.AssertDestination(destination, Name);

        target.Call(starts, [target.Constant(Word, Named(destination, keys, parameters))]);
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

        target.Call(goes, [target.Constant(Word, Named(destination, keys, parameters))]);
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

        target.Call(goesWhen, [condition, target.Constant(Word, Named(destination, keys, parameters))]);
    }

    private static ulong Folded(int bits)
    {
        return (1UL << (Redirections.ConditionBits - bits)) - 1UL;
    }

    private static ulong Width(FormParameters parameters)
    {
        return 1UL << (int)parameters.Number(TableBits);
    }

    private static ulong Stride(ControlKeys keys, FormParameters parameters)
    {
        return keys.Keyed
            ? ((keys.Key() >> StrideShift) & (Width(parameters) - 1UL)) | 1UL
            : (keys.Word(TableStride) % Width(parameters)) | 1UL;
    }

    private static ulong Origin(ControlKeys keys, FormParameters parameters)
    {
        if (keys.Keyed) return ((keys.Key() >> OriginShift) ^ Mixed(keys, parameters)) & (Width(parameters) - 1UL);

        var origin = keys.Word(TableOrigin) % Width(parameters);

        return origin == 0UL && Stride(keys, parameters) == 1UL ? 1UL : origin;
    }

    private static ulong Mixed(ControlKeys keys, FormParameters parameters)
    {
        var mix = keys.Word(TableOrigin);
        var origin = ((keys.Key() >> OriginShift) ^ mix) & (Width(parameters) - 1UL);

        return origin == 0UL && Stride(keys, parameters) == 1UL ? mix ^ 1UL : mix;
    }

    private static ulong Fold(ControlKeys keys, FormParameters parameters)
    {
        return keys.Word(PositionFold) & Folded((int)parameters.Number(TableBits));
    }

    private static ulong Written(ulong position, ControlKeys keys, FormParameters parameters)
    {
        var stepped = unchecked(position * Stride(keys, parameters) + Origin(keys, parameters));

        return stepped & (Width(parameters) - 1UL);
    }

    private static ulong Positioned(ulong entry, ControlKeys keys, FormParameters parameters)
    {
        var mask = Width(parameters) - 1UL;
        for (var position = 0UL; position <= mask; position++)
            if (Written(position, keys, parameters) == entry)
                return position;

        throw new EmissionException(
            $"The Control form '{Name}' has no entry for {entry}. Its table is not a permutation of its own "
            + "positions.");
    }

    private static long Named(long destination, ControlKeys keys, FormParameters parameters)
    {
        var bits = (int)parameters.Number(TableBits);
        var mask = Width(parameters) - 1UL;
        var position = (ulong)destination;
        var low = Positioned(position & mask, keys, parameters);
        var high = ((position >> bits) ^ Fold(keys, parameters) ^ keys.Key()) & Folded(bits);

        return unchecked((long)((high << bits) | low));
    }
}
