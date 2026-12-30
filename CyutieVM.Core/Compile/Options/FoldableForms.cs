namespace CyutieVM.Core.Compile.Options;

/// <summary>
///     Lists the forms a simplifier removes, folds or assumes without the build's secrets. Each is off unless
///     requested.
/// </summary>
internal sealed record FoldableForms
{
    public const string All = "all";

    /// <summary>Gets the names a list may contain in the order a build reports them.</summary>
    public static IReadOnlyList<string> Names { get; } =
    [
        "identity-predicates", "linear-rewrites", "zero-terms", "respelled-arms", "literal-pairs", "body-splits"
    ];

    public bool IdentityPredicates { get; init; }

    public bool LinearRewrites { get; init; }

    public bool ZeroTerms { get; init; }

    /// <summary>Gets whether a run is written again using other operators.</summary>
    public bool RespelledArms { get; init; }

    /// <summary>
    ///     Gets whether a number is written as a chosen value and its remainder with no key value between.
    /// </summary>
    public bool LiteralPairs { get; init; }

    /// <summary>
    ///     Gets whether a runtime, thunk or wrapper body has one of its constants split or a pair that cancels added.
    /// </summary>
    public bool BodySplits { get; init; }

    public bool Any => IdentityPredicates || LinearRewrites || ZeroTerms || RespelledArms || LiteralPairs || BodySplits;

    /// <summary>Parses a comma separated list of names.</summary>
    public static FoldableForms Parse(string list)
    {
        var forms = new FoldableForms();
        foreach (var name in list.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            forms = name switch
            {
                All => new FoldableForms
                {
                    IdentityPredicates = true,
                    LinearRewrites = true,
                    ZeroTerms = true,
                    RespelledArms = true,
                    LiteralPairs = true,
                    BodySplits = true
                },
                "identity-predicates" => forms with { IdentityPredicates = true },
                "linear-rewrites" => forms with { LinearRewrites = true },
                "zero-terms" => forms with { ZeroTerms = true },
                "respelled-arms" => forms with { RespelledArms = true },
                "literal-pairs" => forms with { LiteralPairs = true },
                "body-splits" => forms with { BodySplits = true },
                _ => throw new ArgumentException(
                    $"'{name}' is not a foldable form. They are {string.Join(", ", Names)} and {All}.", nameof(list))
            };

        return forms;
    }

    /// <summary>Lists the names of the forms that are on.</summary>
    public IReadOnlyList<string> On()
    {
        List<string> on = [];
        if (IdentityPredicates) on.Add(Names[0]);
        if (LinearRewrites) on.Add(Names[1]);
        if (ZeroTerms) on.Add(Names[2]);
        if (RespelledArms) on.Add(Names[3]);
        if (LiteralPairs) on.Add(Names[4]);
        if (BodySplits) on.Add(Names[5]);

        return on;
    }
}
