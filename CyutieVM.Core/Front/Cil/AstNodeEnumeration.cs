using AsmResolver.PE.DotNet.Cil;
using Echo.Ast;

namespace CyutieVM.Core.Front.Cil;

internal static class AstNodeEnumeration
{
    /// <summary>Returns <paramref name="root" /> and every node under it in pre-order.</summary>
    public static IReadOnlyList<AstNode<CilInstruction>> GetAllNodes(this AstNode<CilInstruction> root)
    {
        return root.GetDescendants()
            .Prepend(root)
            .OfType<AstNode<CilInstruction>>()
            .Where(node => node is not HandlerClause<CilInstruction>)
            .ToList();
    }
}
