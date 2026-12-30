using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Emit;

/// <summary>Assigns each program the Program form that writes it, names it and numbers its positions.</summary>
internal sealed class ProgramForms
{
    // The shares out of 256 of repeating and other programs that are written fast. The fast set is mostly the hot
    // programs without being exactly them.
    private const int RepeatingShare = 224;

    private const int OnceShare = 48;

    private const ulong Domain = 0x46_41_53_54_53_45_54_53UL;

    private readonly ProgramFormChoice _drawn;
    private readonly ProgramFormChoice? _fast;
    private readonly IReadOnlySet<int> _fastPrograms;

    private ProgramForms(ProgramFormChoice drawn, ProgramFormChoice? fast, IReadOnlySet<int> fastPrograms)
    {
        _drawn = drawn;
        _fast = fast;
        _fastPrograms = fastPrograms;
    }

    /// <summary>Gets the form that the engine's own routines are written for.</summary>
    public ProgramFormChoice Engine => _drawn;

    /// <summary>
    ///     Returns the forms a description chooses or <see langword="null" /> if the catalog has no provider for one.
    /// </summary>
    public static ProgramForms? Of(
        FormDescription description,
        FormCatalog catalog,
        IEnumerable<int> programs,
        IReadOnlySet<int> repeated,
        ulong seed)
    {
        var chosen = description.Of(Requirement.Program);
        if (catalog.Find(Requirement.Program, chosen.Form) is not IProgramForm form) return null;

        var drawn = new ProgramFormChoice(form, chosen.Parameters);
        if (description.FastProgram is not { } second
            || catalog.Find(Requirement.Program, second.Form) is not IProgramForm fast)
            return new ProgramForms(drawn, null, new HashSet<int>());

        HashSet<int> fastPrograms = [];
        foreach (var program in programs.Order())
        {
            var share = repeated.Contains(program) ? RepeatingShare : OnceShare;
            if ((int)(new WordStream(seed ^ (ulong)program, Domain).Next() & 0xFF) < share)
                fastPrograms.Add(program);
        }

        return new ProgramForms(drawn, new ProgramFormChoice(fast, second.Parameters), fastPrograms);
    }

    public ProgramFormChoice For(int program)
    {
        return _fast is { } fast && _fastPrograms.Contains(program) ? fast : _drawn;
    }
}
