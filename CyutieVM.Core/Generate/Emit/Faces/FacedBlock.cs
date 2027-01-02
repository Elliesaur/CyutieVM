namespace CyutieVM.Core.Generate.Emit.Faces;

/// <summary>
///     Holds one basic block of a routine as statements. The stack is empty before and after each of them.
/// </summary>
internal sealed class FacedBlock
{
    public FacedBlock(IReadOnlyList<FacedStatement> statements, bool continues, bool isProtected)
    {
        Ends = statements.Count > 0 && FacedBody.Leaves(statements[^1].Last) ? statements[^1] : null;
        Statements = Ends is null ? statements : [.. statements.Take(statements.Count - 1)];
        Continues = continues;
        IsProtected = isProtected;
    }

    /// <summary>Gets the statements that do not leave the block.</summary>
    public IReadOnlyList<FacedStatement> Statements { get; }

    /// <summary>Gets the statement that leaves the block. <c>null</c> means the next block follows.</summary>
    public FacedStatement? Ends { get; }

    /// <summary>Gets whether the next block can follow this one.</summary>
    public bool Continues { get; }

    /// <summary>Gets whether the block is a part of what a handler protects or of the handler.</summary>
    public bool IsProtected { get; }
}
