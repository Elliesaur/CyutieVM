namespace CyutieVM.Core;

/// <summary>How extraction chooses among equivalent forms.</summary>
public enum ExtractionPolicy
{
    /// <summary>Chooses the cheapest of the equivalent forms.</summary>
    Cost,

    /// <summary>Chooses per build and per site among the forms within a cost budget of the cheapest.</summary>
    Hardening
}
