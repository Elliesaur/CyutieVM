namespace CyutieVM.Core.Protection.Model;

/// <summary>What a protection changes.</summary>
public enum ProtectionRank
{
    /// <summary>Changes how the program is written and nothing else.</summary>
    Representation,

    /// <summary>Changes how many observations an attacker needs.</summary>
    Observations,

    /// <summary>Changes the substrate the attacker executes on.</summary>
    Substrate,

    /// <summary>Changes the function computed.</summary>
    Function
}
