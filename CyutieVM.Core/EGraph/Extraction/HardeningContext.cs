namespace CyutieVM.Core.EGraph.Extraction;

/// <summary>
///     The per-method inputs of <see cref="ExtractionPolicy.Hardening" />. Budget is the allowed multiple of the
///     cheapest cost and Variant selects one of several extractions of the same code.
/// </summary>
internal sealed record HardeningContext(
    KeySchedule Keys, int MethodProgramIndex, double Budget, int Variant = 0);
