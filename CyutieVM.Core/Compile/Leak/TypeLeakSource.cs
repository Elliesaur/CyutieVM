namespace CyutieVM.Core.Compile.Leak;

/// <summary>Specifies where a type that an attacker can name for free was found.</summary>
internal enum TypeLeakSource
{
    HostCallSignature,

    ExternalTypeTable,

    SurvivingBody,

    /// <summary>A layout row that survives only while surviving code refers to its type.</summary>
    LayoutRow
}
