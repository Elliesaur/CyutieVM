using CyutieVM.Core.Crypto.Primitives;
using CyutieVM.Core.EGraph;
using CyutieVM.Core.Vm;

namespace CyutieVM.Core.Select.Sets;

internal static class InstructionSetSelector
{
    public const int MostOperations = 256;

    /// <summary>The maximum number of operations in a set that a program is written in.</summary>
    public const int MostEncodings = 32;

    /// <summary>The maximum number of operations in a narrowed set.</summary>
    public const int MostEncodingsShown = 14;

    private const int BitwiseFewest = 2;

    public const int FewestEncodings = 8;

    private const int DrawAttempts = 64;

    private static readonly IReadOnlyList<(string Name, Term Term)> Bitwise =
    [
        ("or", Term.Of(ENodeOp.Or, X, Y)),
        ("xor", Term.Of(ENodeOp.Xor, X, Y)),
        ("and", Term.Of(ENodeOp.And, X, Y)),
        ("not", Term.Of(ENodeOp.Not, X)),
        ("or not", Term.Of(ENodeOp.Or, X, Term.Of(ENodeOp.Not, Y))),
        ("not and", Term.Of(ENodeOp.And, Term.Of(ENodeOp.Not, X), Y)),
        ("implies", Term.Of(ENodeOp.Or, Term.Of(ENodeOp.Not, X), Y)),
        ("nand", Term.Of(ENodeOp.Not, Term.Of(ENodeOp.And, X, Y))),
        ("nor", Term.Of(ENodeOp.Not, Term.Of(ENodeOp.Or, X, Y))),
        ("xnor", Term.Of(ENodeOp.Not, Term.Of(ENodeOp.Xor, X, Y))),
        ("and not", Term.Of(ENodeOp.And, X, Term.Of(ENodeOp.Not, Y))),
        (Isa.Complementing, Term.Of(ENodeOp.Not, Y))
    ];

    private static readonly IReadOnlyList<(string Name, Term Term)> NamedTerms =
    [
        ("add", Term.Of(ENodeOp.Add, X, Y)),
        ("multiply", Term.Of(ENodeOp.Mul, X, Y)),
        ("subtract", Term.Of(ENodeOp.Sub, X, Y)),
        ("multiply add", Term.Of(ENodeOp.Add, Term.Of(ENodeOp.Mul, X, Y), X)),
        ("add shifted once", Shifted(ENodeOp.Add, 1)),
        ("average", Term.Of(ENodeOp.Shr, Term.Of(ENodeOp.Add, X, Y), Term.Literal(1))),
        ("reverse subtract", Term.Of(ENodeOp.Sub, Y, X)),
        ("negate", Term.Of(ENodeOp.Sub, Term.Literal(0), X)),
        ("increment", Term.Of(ENodeOp.Add, X, Term.Literal(1))),
        ("decrement", Term.Of(ENodeOp.Sub, X, Term.Literal(1))),
        ("add twice", Term.Of(ENodeOp.Add, X, Term.Of(ENodeOp.Add, Y, Y))),
        ("double", Term.Of(ENodeOp.Add, X, X)),
        ("triple", Term.Of(ENodeOp.Add, X, Term.Of(ENodeOp.Add, X, X))),
        ("square", Term.Of(ENodeOp.Mul, X, X)),
        ("add shifted twice", Shifted(ENodeOp.Add, 2)),
        ("add shifted thrice", Shifted(ENodeOp.Add, 3)),
        ("subtract shifted once", Shifted(ENodeOp.Sub, 1)),
        ("increment by two", Term.Of(ENodeOp.Add, X, Term.Literal(2))),
        ("decrement by two", Term.Of(ENodeOp.Sub, X, Term.Literal(2))),
        ("halve", Term.Of(ENodeOp.Shr, X, Term.Literal(1))),
        ("third", Term.Of(ENodeOp.DivUn, X, Term.Literal(3)))
    ];

    private static readonly IReadOnlyList<(string Name, Term Term, Func<ulong, ulong, bool> Traps)>
        Trapping =
        [
            ("divide", Term.Of(ENodeOp.DivUn, X, Y), Divisor),
            ("divide signed", Term.Of(ENodeOp.Div, X, Y), SignedDivisor),
            ("remainder", Term.Of(ENodeOp.RemUn, X, Y), Divisor),
            ("remainder signed", Term.Of(ENodeOp.Rem, X, Y), SignedDivisor),
            ("modulo", Term.Of(ENodeOp.RemUn,
                Term.Of(ENodeOp.Add, Term.Of(ENodeOp.RemUn, X, Y), Y), Y), Divisor)
        ];

    private static readonly IReadOnlyList<(string Name, Term Term)> Moving =
    [
        ("shift left", Term.Of(ENodeOp.Shl, X, Y)),
        ("shift right", Term.Of(ENodeOp.Shr, X, Y)),

        // Overwrite only returns its second operand. It is never chosen at random and is included only on request.
        (Isa.Overwrite, Y)
    ];

    private static readonly IReadOnlyList<(string Name, Term Term)> Rotations =
    [
        ("rotate right", Term.Of(ENodeOp.Or,
            Term.Of(ENodeOp.Shr, X, Y),
            Term.Of(ENodeOp.Shl, X, Term.Of(ENodeOp.Sub, Term.Literal(64), Y)))),
        ("rotate left", Term.Of(ENodeOp.Or,
            Term.Of(ENodeOp.Shl, X, Y),
            Term.Of(ENodeOp.Shr, X, Term.Of(ENodeOp.Sub, Term.Literal(64), Y)))),
        ("shift left one", Term.Of(ENodeOp.Shl, X, Term.Literal(1))),
        ("shift left eight", Term.Of(ENodeOp.Shl, X, Term.Literal(8))),
        ("shift right one", Term.Of(ENodeOp.Shr, X, Term.Literal(1))),
        ("shift right eight", Term.Of(ENodeOp.Shr, X, Term.Literal(8))),
        ("shift right thirty two", Term.Of(ENodeOp.Shr, X, Term.Literal(32))),
        ("swap halves", Term.Of(ENodeOp.Or,
            Term.Of(ENodeOp.Shr, X, Term.Literal(32)),
            Term.Of(ENodeOp.Shl, X, Term.Literal(32))))
    ];

    private static readonly ulong[] Samples =
    [
        0, 1, 2, 7, 63, 255, 4096, ulong.MaxValue, ulong.MaxValue - 1,
        0x8000000000000000, 0x0123456789ABCDEF
    ];

    private static Term Shifted(ENodeOp op, int places)
    {
        return Term.Of(op, X, Term.Of(ENodeOp.Shl, Y, Term.Literal((ulong)places)));
    }

    private static Term X => Term.Reads(true);

    private static Term Y => Term.Reads(false);

    public static SetDefinition FromSeed(
        ulong buildSeed,
        int level = 0,
        bool raising = false,
        IReadOnlyList<string>? require = null,
        IReadOnlyList<string>? exclude = null,
        int? widest = null)
    {
        var random = new SeededRandom(buildSeed, (ulong)level);
        var ceiling = widest ?? MostEncodings;

        string? refused = null;
        for (var attempt = 0; attempt < DrawAttempts; attempt++)
        {
            var chosen = Draw(random, level, raising, require, exclude, ceiling);

            refused = GetNonViableReason(chosen);
            if (refused is null) return chosen;
        }

        throw new NotSupportedException(
            $"No viable instruction set was found for this build's seed at level {level} in {DrawAttempts} attempts. "
            + $"The last was rejected because {refused} Retrying cannot help because the choice depends only on the "
            + "seed.");
    }

    private static string? GetNonViableReason(SetDefinition chosen)
    {
        if (chosen.Operations.Count < FewestEncodings)
            return $"it has {chosen.Operations.Count} operations but a set that reaches every two-bit function and "
                   + $"every jump sense needs {FewestEncodings}.";

        if (chosen.GetNotEmittableReason() is { } unemittable) return $"{unemittable}.";

        return SetEncoder.GetNotEncodableReason(chosen) is { } unspellable ? $"{unspellable}." : null;
    }

    private static SetDefinition Draw(
        SeededRandom random, int level, bool raising, IReadOnlyList<string>? require,
        IReadOnlyList<string>? exclude, int ceiling)
    {
        var wanted = require ?? [];
        var withheld = exclude ?? [];

        List<OperationDefinition> operations =
        [
            .. Required(NamedTerms, OperationGroup.Arithmetic, "add"),
            .. Required(Moving, OperationGroup.BitMovement, "shift left", "shift right"),
            .. Wanted(wanted),
            .. LessJumps(),
            HostCall()
        ];

        // The minimum leaves room for the bitwise members needed to encode every function of two inputs. A set that a
        // level reads is filled to the ceiling because interpreters pay for each synthesized instruction.
        var forced = operations.Count + BitwiseFewest;
        var width = ceiling < MostEncodings
            ? Spread(random, forced < FewestEncodings ? FewestEncodings : forced, ceiling)
            : ceiling;

        HashSet<string> taken = ["add", .. wanted, .. withheld];

        // Without a limit per group one group often takes the whole budget.
        operations.AddRange(
            Some(random, Bitwise, OperationGroup.Bitwise, BitwiseFewest,
                Share(operations, 4, width), taken));
        operations.AddRange(
            Some(random, NamedTerms, OperationGroup.Arithmetic, 0, Share(operations, 3, width), taken));
        if (raising) operations.AddRange(Trapped(random, 0, Share(operations, 4, width), taken));
        operations.AddRange(
            Some(random, Rotations, OperationGroup.BitMovement, 0, Share(operations, 1, width), taken));
        operations.AddRange(Jumps(random, 0, Share(operations, 2, width)));
        Fill(random, operations, raising, withheld, width);
        Shuffle(random, operations);

        return new SetDefinition($"chosen at level {level}", operations);
    }

    private static int Spread(SeededRandom random, int fewest, int most)
    {
        if (most <= fewest) return fewest;

        return fewest + random.Next(most - fewest + 1);
    }

    private static int Room(IReadOnlyCollection<OperationDefinition> chosen, int ceiling)
    {
        return ceiling - chosen.Count;
    }

    private static void Shuffle(SeededRandom random, List<OperationDefinition> operations)
    {
        for (var at = operations.Count - 1; at > 0; at--)
        {
            var other = random.Next(at + 1);
            (operations[at], operations[other]) = (operations[other], operations[at]);
        }
    }

    private static int Front(SeededRandom random, int count)
    {
        var least = count;
        for (var draw = 0; draw < 3; draw++)
        {
            var at = random.Next(count);
            if (at < least) least = at;
        }

        return least;
    }

    private static int Share(IReadOnlyCollection<OperationDefinition> chosen, int share, int ceiling)
    {
        var room = Room(chosen, ceiling);

        return room < share ? room : share;
    }

    private static IReadOnlyList<OperationDefinition> LessJumps()
    {
        return [Jump(BranchSense.Less), Jump(BranchSense.LessOrEqual)];
    }

    private static IReadOnlyList<OperationDefinition> Trapped(
        SeededRandom random, int fewest, int most, IReadOnlyCollection<string>? excluding = null)
    {
        var offered = Trapping
            .Where(candidate => excluding is null || !excluding.Contains(candidate.Name))
            .ToList();

        var ceiling = Math.Min(most, offered.Count);
        if (ceiling < fewest) return [];

        var wanted = fewest + random.Next(ceiling - fewest + 1);

        HashSet<int> picked = [];
        List<OperationDefinition> chosen = [];
        for (var attempt = 0; attempt < offered.Count * 4 && chosen.Count < wanted; attempt++)
        {
            var index = random.Next(offered.Count);
            if (!picked.Add(index)) continue;

            var (name, term, traps) = offered[index];
            chosen.Add(MakeOperation(name, OperationGroup.Arithmetic, term, traps) with
            {
                Traps = traps,
                Fault = SynthesizedFault.DivideByZero
            });
        }

        return chosen;
    }

    private static IReadOnlyList<OperationDefinition> Wanted(IReadOnlyList<string> names)
    {
        List<OperationDefinition> wanted = [];
        foreach (var name in names)
        {
            var found = (IReadOnlyList<OperationDefinition>)
            [
                .. Required(NamedTerms, OperationGroup.Arithmetic, name),
                .. Required(Bitwise, OperationGroup.Bitwise, name),
                .. Required(Moving, OperationGroup.BitMovement, name),
                .. Required(Rotations, OperationGroup.BitMovement, name),
                .. Guarded(name)
            ];

            if (found.Count == 0)
                throw new NotSupportedException(
                    $"No operation named '{name}' exists.");

            wanted.AddRange(found);
        }

        return wanted;
    }

    private static IReadOnlyList<OperationDefinition> Guarded(string name)
    {
        List<OperationDefinition> found = [];
        foreach (var (candidate, term, traps) in Trapping)
            if (string.Equals(candidate, name, StringComparison.Ordinal))
                found.Add(MakeOperation(candidate, OperationGroup.Arithmetic, term, traps) with
                {
                    Traps = traps,
                    Fault = SynthesizedFault.DivideByZero
                });

        return found;
    }

    private static IReadOnlyList<OperationDefinition> Required(
        IReadOnlyList<(string Name, Term Term)> available, OperationGroup group, params string[] names)
    {
        List<OperationDefinition> required = [];
        foreach (var name in names)
        foreach (var (candidate, term) in available)
            if (string.Equals(candidate, name, StringComparison.Ordinal))
                required.Add(MakeOperation(candidate, group, term));

        return required;
    }

    private static IReadOnlyList<OperationDefinition> Some(
        SeededRandom random,
        IReadOnlyList<(string Name, Term Term)> available,
        OperationGroup group,
        int fewest,
        int most,
        IReadOnlyCollection<string>? excluding = null)
    {
        var offered = available
            .Where(candidate => excluding is null || !excluding.Contains(candidate.Name))
            .ToList();

        var ceiling = Math.Min(most, offered.Count);
        if (ceiling < fewest) return [];

        var wanted = fewest + random.Next(ceiling - fewest + 1);

        HashSet<int> picked = [];
        List<OperationDefinition> chosen = [];
        for (var attempt = 0; attempt < offered.Count * 4 && chosen.Count < wanted; attempt++)
        {
            var index = Front(random, offered.Count);
            if (!picked.Add(index)) continue;

            var (name, term) = offered[index];
            chosen.Add(MakeOperation(name, group, term));
        }

        return chosen;
    }

    private static OperationDefinition MakeOperation(
        string name, OperationGroup group, Term term, Func<ulong, ulong, bool>? traps = null)
    {
        var flags = group == OperationGroup.Arithmetic ? term.Leaves : FlagRule.None;
        var roles = flags == FlagRule.None ? OperationRole.None : OperationRole.FlagSetter;

        // A trapping operation has no result for a zero operand and gets neither role. Samples only check what the
        // shape implies and a mismatch is a defect in the reduction.
        if (traps is null && term.PassesSecond())
            roles |= Sampled(term.Apply(0, 0) == 0 && Samples.All(word => term.Apply(0, word) == word), name,
                OperationRole.Move);
        if (traps is null && term.VanishesWithSecond())
            roles |= Sampled(Samples.All(word => term.Apply(word, 0) == 0), name, OperationRole.Clear);

        return new OperationDefinition(
            name, group, roles, (graph, a, b) => term.Build(graph, a, b), term.Apply)
        {
            Flags = flags,
            Term = term
        };
    }

    private static OperationRole Sampled(bool agrees, string name, OperationRole role)
    {
        return agrees
            ? role
            : throw new InvalidOperationException(
                $"The operation '{name}' reduces to {role} by its shape but a sample value gives a different result. "
                + "The reduction is wrong.");
    }

    private static bool Divisor(ulong dividend, ulong divisor)
    {
        return divisor == 0;
    }

    private static bool SignedDivisor(ulong dividend, ulong divisor)
    {
        return divisor == 0 || (dividend == 0x8000000000000000UL && divisor == ulong.MaxValue);
    }

    private static IReadOnlyList<OperationDefinition> Jumps(
        SeededRandom random, int fewest, int most, IReadOnlyCollection<string>? excluding = null)
    {
        // Ordered by savings. A jump on equality shortens every equality branch and a jump on greater shortens none.
        BranchSense[] senses =
        [
            BranchSense.Equal, BranchSense.NotEqual,
            BranchSense.Greater, BranchSense.GreaterOrEqual
        ];

        var offered = senses
            .Select(Jump)
            .Where(jump => excluding is null || !excluding.Contains(jump.Name))
            .ToList();

        var ceiling = Math.Min(most, offered.Count);
        if (ceiling < fewest) return [];

        var wanted = fewest + random.Next(ceiling - fewest + 1);

        HashSet<int> picked = [];
        List<OperationDefinition> chosen = [];
        for (var attempt = 0; attempt < offered.Count * 4 && chosen.Count < wanted; attempt++)
        {
            var index = Front(random, offered.Count);
            if (!picked.Add(index)) continue;

            chosen.Add(offered[index]);
        }

        return chosen;
    }

    private static void Fill(
        SeededRandom random, List<OperationDefinition> operations, bool raising,
        IReadOnlyList<string> withheld, int ceiling)
    {
        HashSet<string> carried =
            new(operations.Select(operation => operation.Name).Concat(withheld), StringComparer.Ordinal);
        var groups = raising ? 5 : 4;

        for (var attempt = 0; attempt < MostEncodings * 8 && operations.Count < ceiling; attempt++)
        {
            var group = random.Next(groups);

            var chosen = group switch
            {
                0 => Some(random, Bitwise, OperationGroup.Bitwise, 1, 1, carried),
                1 => Some(random, NamedTerms, OperationGroup.Arithmetic, 1, 1, carried),
                2 => Some(random, Rotations, OperationGroup.BitMovement, 1, 1, carried),
                3 => Jumps(random, 1, 1, carried),
                _ => Trapped(random, 1, 1, carried)
            };

            foreach (var operation in chosen)
            {
                carried.Add(operation.Name);
                operations.Add(operation);
            }
        }
    }

    private static OperationDefinition Jump(BranchSense sense)
    {
        return new OperationDefinition(
            $"jump if {BranchSenses.NameOf(sense)}", OperationGroup.Conditional, OperationRole.None,
            NoExpression, NoValue) { TransfersOn = sense };
    }

    private static OperationDefinition HostCall()
    {
        return new OperationDefinition("syscall", OperationGroup.External, OperationRole.None,
            NoExpression, NoValue);
    }

    private static EClassId NoExpression(EGraph.EGraph graph, EClassId a, EClassId b)
    {
        throw new NotSupportedException(
            "This operation transfers control or leaves the program. It computes no value and has no expression.");
    }

    private static ulong NoValue(ulong a, ulong b)
    {
        throw new NotSupportedException(
            "This operation transfers control or leaves the program and computes no value.");
    }
}
