using CyutieVM.Core.Generate.Emit.Keys;

namespace CyutieVM.Core.Compile.ParserTricks;

/// <summary>A value the engine takes from a parser trick as the program runs.</summary>
internal sealed record TrickOffer(string Trick, OfferKind Kind, Func<ImageFacts, TrickValue?> Resolve);
