using System.Buffers.Binary;
using AsmResolver;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;

namespace CyutieVM.Core.Compile.ParserTricks.Bodies;

internal sealed class CodeWriter
{
    private const int FinallyClause = 2;
    private const ushort MaxStack = 8;

    private readonly List<byte> _clauses = [];
    private readonly List<byte> _code = [];

    public int Position => _code.Count;

    /// <summary>Gets or sets the signature of the locals or zero where the body has none.</summary>
    public MetadataToken Locals { get; set; } = MetadataToken.Zero;

    public CodeWriter Write(params ReadOnlySpan<CilCode> instructions)
    {
        foreach (var code in instructions)
        {
            if ((int)code > byte.MaxValue) _code.Add((byte)((int)code >> 8));

            _code.Add((byte)code);
        }

        return this;
    }

    public CodeWriter Write(CilCode code, int operand)
    {
        _code.Add((byte)code);
        AddNumber(_code, operand);

        return this;
    }

    /// <summary>
    ///     Writes a branch with no target and returns the position to pass to <see cref="SetTarget(int)" />.
    /// </summary>
    public int WriteBranch(CilCode code)
    {
        Write(code, 0);

        return Position;
    }

    public CodeWriter WriteBranch(CilCode code, int target)
    {
        return Write(code, target - Position - 5);
    }

    /// <summary>Writes a switch whose targets are set later and returns its position.</summary>
    public int WriteSwitch(int targets)
    {
        Write(CilCode.Switch, targets);
        var at = Position;
        _code.AddRange(new byte[targets * sizeof(int)]);

        return at;
    }

    public void SetTarget(int targets, int target)
    {
        var end = targets + (BinaryPrimitives.ReadInt32LittleEndian(
            _code.GetRange(targets - sizeof(int), sizeof(int)).ToArray()) * sizeof(int));
        SetNumber(targets + (target * sizeof(int)), Position - end);
    }

    public void SetTarget(int branch)
    {
        SetNumber(branch - sizeof(int), Position - branch);
    }

    /// <summary>
    ///     Gets or sets whether the clauses go in a kind of table the runtime does not know and leaves out.
    /// </summary>
    public bool HidesClauses { get; set; }

    public void AddFinally(int start, int handler, int end)
    {
        foreach (var number in (ReadOnlySpan<int>)
                 [FinallyClause, start, handler - start, handler, end - handler, 0])
            AddNumber(_clauses, number);
    }

    public void AddCatch(int start, int handler, int end, MetadataToken type)
    {
        foreach (var number in (ReadOnlySpan<int>)
                 [0, start, handler - start, handler, end - handler, unchecked((int)type.ToUInt32())])
            AddNumber(_clauses, number);
    }

    public CilRawFatMethodBody CreateBody()
    {
        var body = new CilRawFatMethodBody(
            CilMethodBodyAttributes.Fat, MaxStack, Locals, new DataSegment([.. _code]));
        if (_clauses.Count > 0)
        {
            body.HasSections = true;
            var kind = CilExtraSectionAttributes.EHTable | CilExtraSectionAttributes.FatFormat;
            if (HidesClauses) kind |= CilExtraSectionAttributes.OptILTable;
            body.ExtraSections.Add(new CilExtraSection(kind, [.. _clauses]));
        }

        return body;
    }

    private void SetNumber(int at, int number)
    {
        Span<byte> encoded = stackalloc byte[sizeof(int)];
        BinaryPrimitives.WriteInt32LittleEndian(encoded, number);
        for (var part = 0; part < encoded.Length; part++) _code[at + part] = encoded[part];
    }

    private static void AddNumber(List<byte> bytes, int number)
    {
        Span<byte> encoded = stackalloc byte[sizeof(int)];
        BinaryPrimitives.WriteInt32LittleEndian(encoded, number);
        bytes.AddRange(encoded);
    }
}
