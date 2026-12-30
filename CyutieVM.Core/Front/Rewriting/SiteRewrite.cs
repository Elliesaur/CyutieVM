using AsmResolver.DotNet.Code.Cil;
using CyutieVM.Core.Front.Cil.Patterns;

namespace CyutieVM.Core.Front.Rewriting;

/// <summary>A rewrite of sites in method bodies. All sites of a body are found before any is changed.</summary>
internal abstract class SiteRewrite<TSite> : IInputRewrite
{
    public void Apply(RewriteContext context)
    {
        var bodies = context.Module.GetAllTypes()
            .SelectMany(type => type.Methods)
            .Select(method => method.CilMethodBody)
            .OfType<CilMethodBody>()
            .Where(body => MayHold(context, body))
            .ToList();
        foreach (var body in bodies)
        {
            var sites = Sites(context, LiftedBody.Of(body)).ToList();
            if (sites.Count == 0) continue;

            foreach (var site in sites) Rewrite(context, body, site);
            Finish(body);
        }
    }

    /// <summary>Determines without flow analysis whether a body may hold a site.</summary>
    protected abstract bool MayHold(RewriteContext context, CilMethodBody body);

    protected abstract IEnumerable<TSite> Sites(RewriteContext context, LiftedBody body);

    protected abstract void Rewrite(RewriteContext context, CilMethodBody body, TSite site);

    /// <summary>Settles a rewritten body. By default it recalculates offsets.</summary>
    protected virtual void Finish(CilMethodBody body)
    {
        body.Instructions.CalculateOffsets();
    }
}
