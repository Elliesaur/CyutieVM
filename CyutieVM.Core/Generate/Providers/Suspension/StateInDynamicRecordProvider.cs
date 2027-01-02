namespace CyutieVM.Core.Generate.Providers.Suspension;

/// <summary>
/// Keeps the state of a stopped activation in a record from the extent. The record's address names it.
/// </summary>
internal sealed class StateInDynamicRecordProvider : DynamicRecordProvider
{
    public const string Name = "state-in-dynamic-record";

    public override string Form => Name;

    protected override ulong Domain => 0x53_55_53_50_52_45_43_44UL;
}
