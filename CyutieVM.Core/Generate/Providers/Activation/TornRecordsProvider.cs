using System.Numerics;
using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Providers.Activation;

/// <summary>
///     Tears up the record of each activation. A formula drawn when it is entered gives every value its place. Two
///     activations of one method keep nothing at the same place.
/// </summary>
internal sealed class TornRecordsProvider : RecordChainProvider
{
    public const string Name = "torn-records";

    private const string FormulaAt = "formula-at";
    private const string FormulaSource = "formula-source";
    private const string FormulaFactor = "formula-factor";
    private const string FormulaStep = "formula-step";

    /// <summary>How many temporaries a formula may be drawn from.</summary>
    private const ulong Sources = 8;

    public override string Form => Name;

    protected override ulong Domain => 0x54_4F_52_4E_52_45_43_53UL;

    protected override int OwnFields => Fields + 1;

    protected override int WidestGap => TornLayout.WidestGap;

    protected override long Rounded(long values)
    {
        return (long)BitOperations.RoundUpToPowerOf2((ulong)values);
    }

    protected override long WidestRecord(long reserved, long widest)
    {
        return reserved + Rounded(widest - OwnFields) + WidestGap;
    }

    protected override FormParameters Extended(
        FormParameters parameters, RequirementSet set, IReadOnlyList<long> fields, WordStream words)
    {
        return parameters
            .WithNumber(FormulaAt, fields[Fields])
            .WithNumber(FormulaSource, (long)(words.Next() % Sources))
            .WithNumber(FormulaFactor, unchecked((long)(words.Next() | 1UL)))
            .WithNumber(FormulaStep, unchecked((long)(words.Next() | 1UL)));
    }

    protected override IRecordLayout DeclareLayout(
        IEngineTarget target, IReadOnlyList<ApiMethod> locations, FormParameters parameters)
    {
        return new TornLayout(
            target,
            locations,
            parameters.Number(ReservedLow),
            parameters.Number(RecordSize),
            parameters.Number(FormulaAt),
            parameters.Number(FormulaSource),
            parameters.Number(FormulaFactor),
            parameters.Number(FormulaStep));
    }
}
