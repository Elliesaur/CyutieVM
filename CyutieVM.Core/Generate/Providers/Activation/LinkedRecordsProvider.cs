namespace CyutieVM.Core.Generate.Providers.Activation;

/// <summary>Stores each activation as a record of the dynamic class linked to the record that entered it.</summary>
internal sealed class LinkedRecordsProvider : RecordChainProvider
{
    public const string Name = "linked-records";

    public override string Form => Name;

    protected override ulong Domain => 0x4C_49_4E_4B_45_44_52_43UL;
}
