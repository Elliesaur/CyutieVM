namespace CyutieVM.Core.Generate.Providers.Masking;

/// <summary>One step of a <see cref="MaskChain" />.</summary>
/// <param name="Operation">What the step does.</param>
/// <param name="Key">Which key of the site it takes if it takes one.</param>
/// <param name="Amount">How far a rotation or a fold shifts.</param>
/// <param name="Factor">The odd factor of a multiplication or a mix.</param>
internal readonly record struct MaskStep(MaskOperation Operation, int Key, int Amount, ulong Factor);
