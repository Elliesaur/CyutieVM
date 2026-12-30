namespace CyutieVM.Core.EGraph.Rules;

internal readonly record struct RuleMatch(EClassId Root, IReadOnlyDictionary<string, EClassId> Bindings);
