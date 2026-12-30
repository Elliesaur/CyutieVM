using CyutieVM.Core.EGraph;

namespace CyutieVM.Core.Generate.Forms;

internal sealed class FormCostTable
{
    private readonly Dictionary<ENodeOp, int> _costs;

    private FormCostTable(Dictionary<ENodeOp, int> costs)
    {
        _costs = costs;
    }

    public static FormCostTable Merging(IEnumerable<(IFormProvider Form, FormParameters Parameters)> forms)
    {
        List<(IFormProvider Form, FormParameters Parameters)> read = [.. forms];
        foreach (var (form, parameters) in read)
        {
            if (form is null) throw new ArgumentException("A form in this merge is null.", nameof(forms));
            if (parameters is null)
                throw new ArgumentException("A form in this merge has no parameters.", nameof(forms));
        }

        // Settle owned operations first to keep the result independent of the order of the forms.
        HashSet<ENodeOp> settled = [];
        Dictionary<ENodeOp, int> costs = new();
        Dictionary<ENodeOp, IFormProvider> priced = new();
        foreach (var (form, parameters) in read)
        {
            var prices = form.CostOf(parameters);
            foreach (var operation in form.PricedOperations)
            {
                if (!prices.TryGetValue(operation, out var cost))
                    throw new FormCompositionException(
                        $"The {form.Requirement} form '{form.Form}' fixes the price of {operation} but gives it no "
                        + "price.");

                settled.Add(operation);
                costs[operation] = Priced(form, operation, cost);
                priced[operation] = form;
            }
        }

        foreach (var (form, parameters) in read)
        foreach (var (operation, cost) in form.CostOf(parameters))
        {
            if (settled.Contains(operation)) continue;

            var stated = Priced(form, operation, cost);
            if (!priced.TryGetValue(operation, out var earlier))
            {
                costs[operation] = stated;
                priced[operation] = form;

                continue;
            }

            if (costs[operation] == stated) continue;

            throw new FormCompositionException(
                $"The {earlier.Requirement} form '{earlier.Form}' prices {operation} at {costs[operation]} and the "
                + $"{form.Requirement} form '{form.Form}' prices it at {stated}. Neither requirement fixes the price "
                + $"of {operation}.");
        }

        return new FormCostTable(costs);
    }

    public int Of(ENodeOp operation)
    {
        return _costs.TryGetValue(operation, out var cost)
            ? cost
            : throw new FormCompositionException(
                $"No form this build chose prices {operation}.");
    }

    private static int Priced(IFormProvider form, ENodeOp operation, int cost)
    {
        if (cost < 0)
            throw new FormCompositionException(
                $"The {form.Requirement} form '{form.Form}' prices {operation} at {cost}. A negative price would make "
                + "extraction repeat the operation without end.");

        return cost;
    }
}
