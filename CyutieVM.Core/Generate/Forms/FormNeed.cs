using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Forms;

/// <summary>Represents one capability a form requires from a form chosen before it.</summary>
internal sealed class FormNeed
{
    public FormNeed(Requirement of, string capability)
    {
        if (capability.Length == 0)
            throw new ArgumentException("A need names the capability it requests.", nameof(capability));
        if (of is Requirement.Progress)
            throw new ArgumentException(
                "No form implements Progress. It cannot be queried.", nameof(of));

        Of = of;
        Capability = capability;
    }

    /// <summary>Gets the requirement whose chosen form has to publish the capability.</summary>
    public Requirement Of { get; }

    public string Capability { get; }

    public override string ToString()
    {
        return $"'{Capability}' of {Of}";
    }
}
