using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Generate.Emit.Masked;

/// <summary>A number as a multiple of a divisor and a remainder below it.</summary>
internal readonly record struct DividedWord(MeaningValue Times, MeaningValue Rest);
