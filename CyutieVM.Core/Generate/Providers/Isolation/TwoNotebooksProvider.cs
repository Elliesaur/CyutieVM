using CyutieVM.Core.Generate.Forms;

namespace CyutieVM.Core.Generate.Providers.Isolation;

/// <summary>
///     Splits every word of a thread's block over two objects. The split is another one each time the word is written.
/// </summary>
internal sealed class TwoNotebooksProvider : IsolationFormBase
{
    public const string Name = "two-notebooks";

    public override string Form => Name;

    protected override BlockClaim Claim => BlockClaim.Stacked;

    protected override BlockWords Words => BlockWords.Halved;

    protected override string Recorded => "off-a-stack-in-two-halves";
}
