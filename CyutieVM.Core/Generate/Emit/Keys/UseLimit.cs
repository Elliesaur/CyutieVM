using AsmResolver.DotNet;

namespace CyutieVM.Core.Generate.Emit.Keys;

/// <summary>Represents how often a reading is made anew before its number is kept.</summary>
/// <param name="Count">The field that counts the readings.</param>
/// <param name="Most">The readings after which the number is kept.</param>
internal sealed record UseLimit(FieldDefinition Count, long Most);
