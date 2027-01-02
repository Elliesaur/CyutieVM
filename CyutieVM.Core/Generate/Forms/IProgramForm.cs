using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Generate.Forms;

internal interface IProgramForm : IFormProvider
{
    /// <summary>Returns which effects this form's reader recovers.</summary>
    IReadOnlySet<MeaningEffect> Recovers(FormParameters parameters);

    bool NamesOperations(FormParameters parameters)
    {
        return false;
    }

    /// <summary>Gets whether a step is called by an address from a book. Its number is compared otherwise.</summary>
    bool CallsByBook => false;

    long NameOf(ProgramLayout laid, int program, FormParameters parameters);

    /// <summary>Returns the value this form uses to mark an activation that ended in a body.</summary>
    long EndedAt(FormParameters parameters);

    long PositionOf(
        ProgramLayout laid,
        MeaningProgram program,
        int operation,
        VariantAssignment variant,
        FormParameters parameters);

    /// <summary>Writes a refusal of a material that names a different operation than the one at a position.</summary>
    void WriteRecovers(
        IReadOnlyList<ApiMethod> family,
        long position,
        MeaningOp operation,
        VariantAssignment variant,
        int operationIndex,
        IEngineTarget target,
        FormParameters parameters);

    /// <summary>
    ///     Writes one program and returns the routine that stores its material. Returns <see langword="null" /> if the
    ///     form keeps programs as routines of its own.
    /// </summary>
    ApiMethod? Write(
        ProgramLayout laid,
        MeaningProgram program,
        VariantAssignment variant,
        IEngineTarget target,
        FormParameters parameters,
        HostWords puts,
        IOperationSink stands);
}
