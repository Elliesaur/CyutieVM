using CyutieVM.Core.EGraph;

namespace CyutieVM.Core.Select.Sets;

/// <summary>Rewrites what a handler computes as an equivalent term chosen per handler.</summary>
internal static class TermForms
{
    private const int MostNodes = 32;

    private static Term Ones => Term.Literal(ulong.MaxValue);

    private static Term One => Term.Literal(1);

    private static Term Nothing => Term.Literal(0);

    internal static Term Rewritten(Term term, FormChooser draw)
    {
        var written = Once(term, draw);

        return written.Size <= MostNodes ? written : term;
    }

    private static Term Once(Term term, FormChooser draw)
    {
        if (term.Operation is not { } operation) return term;

        var left = Once(term.Left!, draw);
        if (term.Right is null) return Unary(operation, left, draw);

        return Binary(operation, left, Once(term.Right, draw), draw);
    }

    private static Term Unary(ENodeOp operation, Term x, FormChooser draw)
    {
        if (operation != ENodeOp.Not) return Term.Of(operation, x);

        return draw.Of(3) switch
        {
            1 => Term.Of(ENodeOp.Xor, x, Ones),
            2 => Term.Of(ENodeOp.Sub, Ones, x),
            _ => Term.Of(ENodeOp.Not, x)
        };
    }

    private static Term Binary(ENodeOp operation, Term x, Term y, FormChooser draw)
    {
        return operation switch
        {
            ENodeOp.Add => Sum(x, y, draw),
            ENodeOp.Sub => Difference(x, y, draw),
            ENodeOp.And => Conjunction(x, y, draw),
            ENodeOp.Or => Disjunction(x, y, draw),
            ENodeOp.Xor => Disparity(x, y, draw),
            ENodeOp.Mul => Product(x, y, draw),
            ENodeOp.Shl => Raised(x, y, draw),
            ENodeOp.Shr => Lowered(x, y, draw),
            ENodeOp.DivUn or ENodeOp.Div => Quotient(operation, x, y, draw),
            ENodeOp.RemUn or ENodeOp.Rem => Remainder(operation, x, y, draw),
            _ => Term.Of(operation, x, y)
        };
    }

    private static Term Sum(Term x, Term y, FormChooser draw)
    {
        return draw.Of(4) switch
        {
            1 => Term.Of(ENodeOp.Sub, x, Term.Of(ENodeOp.Sub, Nothing, y)),
            2 => Term.Of(ENodeOp.Add,
                Term.Of(ENodeOp.Xor, x, y),
                Term.Of(ENodeOp.Shl, Term.Of(ENodeOp.And, x, y), One)),
            3 => Term.Of(ENodeOp.Add,
                Term.Of(ENodeOp.Or, x, y),
                Term.Of(ENodeOp.And, x, y)),
            _ => Term.Of(ENodeOp.Add, x, y)
        };
    }

    private static Term Difference(Term x, Term y, FormChooser draw)
    {
        return draw.Of(3) switch
        {
            1 => Term.Of(ENodeOp.Add, x,
                Term.Of(ENodeOp.Add, Term.Of(ENodeOp.Not, y), One)),
            2 => Term.Of(ENodeOp.Not,
                Term.Of(ENodeOp.Add, Term.Of(ENodeOp.Not, x), y)),
            _ => Term.Of(ENodeOp.Sub, x, y)
        };
    }

    private static Term Conjunction(Term x, Term y, FormChooser draw)
    {
        return draw.Of(4) switch
        {
            1 => Term.Of(ENodeOp.Not,
                Term.Of(ENodeOp.Or,
                    Term.Of(ENodeOp.Not, x), Term.Of(ENodeOp.Not, y))),
            2 => Term.Of(ENodeOp.Sub,
                Term.Of(ENodeOp.Or, x, y), Term.Of(ENodeOp.Xor, x, y)),
            3 => Term.Of(ENodeOp.Sub,
                Term.Of(ENodeOp.Add, x, y), Term.Of(ENodeOp.Or, x, y)),
            _ => Term.Of(ENodeOp.And, x, y)
        };
    }

    private static Term Disjunction(Term x, Term y, FormChooser draw)
    {
        return draw.Of(4) switch
        {
            1 => Term.Of(ENodeOp.Not,
                Term.Of(ENodeOp.And,
                    Term.Of(ENodeOp.Not, x), Term.Of(ENodeOp.Not, y))),
            2 => Term.Of(ENodeOp.Add,
                Term.Of(ENodeOp.Xor, x, y), Term.Of(ENodeOp.And, x, y)),
            3 => Term.Of(ENodeOp.Sub,
                Term.Of(ENodeOp.Add, x, y), Term.Of(ENodeOp.And, x, y)),
            _ => Term.Of(ENodeOp.Or, x, y)
        };
    }

    private static Term Disparity(Term x, Term y, FormChooser draw)
    {
        return draw.Of(4) switch
        {
            1 => Term.Of(ENodeOp.Sub,
                Term.Of(ENodeOp.Or, x, y), Term.Of(ENodeOp.And, x, y)),
            2 => Term.Of(ENodeOp.And,
                Term.Of(ENodeOp.Or, x, y),
                Term.Of(ENodeOp.Not, Term.Of(ENodeOp.And, x, y))),
            3 => Term.Of(ENodeOp.Or,
                Term.Of(ENodeOp.And, x, Term.Of(ENodeOp.Not, y)),
                Term.Of(ENodeOp.And, Term.Of(ENodeOp.Not, x), y)),
            _ => Term.Of(ENodeOp.Xor, x, y)
        };
    }

    private static Term Raised(Term x, Term y, FormChooser draw)
    {
        if (draw.Of(2) != 1) return Term.Of(ENodeOp.Shl, x, y);

        return Term.Of(ENodeOp.Mul, x, Term.Of(ENodeOp.Shl, One, y));
    }

    private static Term Lowered(Term x, Term y, FormChooser draw)
    {
        if (draw.Of(2) != 1) return Term.Of(ENodeOp.Shr, x, y);

        return Term.Of(ENodeOp.DivUn, x, Term.Of(ENodeOp.Shl, One, y));
    }

    private static Term Quotient(ENodeOp operation, Term x, Term y, FormChooser draw)
    {
        if (draw.Of(2) != 1) return Term.Of(operation, x, y);

        var left = operation == ENodeOp.Div ? ENodeOp.Rem : ENodeOp.RemUn;

        return Term.Of(operation, Term.Of(ENodeOp.Sub, x, Term.Of(left, x, y)), y);
    }

    private static Term Remainder(ENodeOp operation, Term x, Term y, FormChooser draw)
    {
        if (draw.Of(2) != 1) return Term.Of(operation, x, y);

        var whole = operation == ENodeOp.Rem ? ENodeOp.Div : ENodeOp.DivUn;

        return Term.Of(ENodeOp.Sub, x,
            Term.Of(ENodeOp.Mul, Term.Of(whole, x, y), y));
    }

    private static Term Product(Term x, Term y, FormChooser draw)
    {
        if (draw.Of(2) != 1) return Term.Of(ENodeOp.Mul, x, y);

        return Term.Of(ENodeOp.Sub, Nothing,
            Term.Of(ENodeOp.Mul, x, Term.Of(ENodeOp.Sub, Nothing, y)));
    }
}
