using CyutieVM.Core.Generate.Forms;

namespace CyutieVM.Core.Generate.Providers.Isolation;

/// <summary>Gives the words of a thread's block other places after a number of writes.</summary>
internal sealed class HotDeskingProvider : IsolationFormBase
{
    public const string Name = "hot-desking";

    public override string Form => Name;

    protected override BlockClaim Claim => BlockClaim.Stacked;

    protected override BlockWords Words => BlockWords.Seated;

    protected override string Recorded => "off-a-stack-in-moving-seats";
}
