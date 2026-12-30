namespace CyutieVM.Core.Generate.Meaning;

/// <summary>Identifies one part of the fault in flight that a run entered by unwinding keeps.</summary>
internal enum FaultPart
{
    Carrier,

    Object,

    Receiver
}
