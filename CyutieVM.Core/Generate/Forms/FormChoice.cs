using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Forms;

internal sealed class FormChoice : IEquatable<FormChoice>
{
    public FormChoice(Requirement requirement, string form, FormParameters parameters)
    {
        if (form.Length == 0) throw new ArgumentException("A chosen form has a name.", nameof(form));
        if (requirement is Requirement.Progress)
            throw new ArgumentException("No form implements Progress and nothing chooses one.", nameof(requirement));

        Requirement = requirement;
        Form = form;
        Parameters = parameters;
    }

    public Requirement Requirement { get; }

    public string Form { get; }

    public FormParameters Parameters { get; }

    public bool EmitsPerSlot { get; init; }

    public bool Equals(FormChoice? other)
    {
        return other is not null
               && Requirement == other.Requirement
               && string.Equals(Form, other.Form, StringComparison.Ordinal)
               && EmitsPerSlot == other.EmitsPerSlot
               && Parameters.Equals(other.Parameters);
    }

    public override bool Equals(object? obj)
    {
        return Equals(obj as FormChoice);
    }

    public override int GetHashCode()
    {
        return HashCode.Combine(Requirement, StringComparer.Ordinal.GetHashCode(Form), EmitsPerSlot, Parameters);
    }
}
