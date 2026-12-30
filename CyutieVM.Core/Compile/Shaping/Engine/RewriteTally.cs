namespace CyutieVM.Core.Compile.Shaping.Engine;

internal sealed class RewriteTally
{
    private const int Uses = 3;

    private readonly int[] _writtenCounts = new int[Uses];
    private readonly int[] _nonlinear = new int[Uses];
    private readonly int[] _pendingWritten = new int[Uses];
    private readonly int[] _pendingNonlinear = new int[Uses];
    private int _provedCount;
    private int _provedNonlinear;
    private int _refusedCount;
    private int _refusedNonlinear;
    private int _encoded;
    private int _refusedEncodings;
    private int _splitRuns;
    private int _splitValues;
    private int _refusedSplits;

    public void Prove(MbaNode form)
    {
        _provedCount++;
        if (form.Nonlinear) _provedNonlinear++;
    }

    public void Refuse(bool nonlinear)
    {
        _refusedCount++;
        if (nonlinear) _refusedNonlinear++;
    }

    public void Offer(FormUse use, MbaNode form)
    {
        _pendingWritten[(int)use]++;
        if (form.Nonlinear) _pendingNonlinear[(int)use]++;
    }

    /// <summary>Counts the forms offered since the last call as written or discards them.</summary>
    public void Resolve(bool replaced)
    {
        for (var use = 0; use < _writtenCounts.Length; use++)
        {
            if (replaced)
            {
                _writtenCounts[use] += _pendingWritten[use];
                _nonlinear[use] += _pendingNonlinear[use];
            }

            _pendingWritten[use] = 0;
            _pendingNonlinear[use] = 0;
        }
    }

    public void Encode(int values)
    {
        _encoded += values;
    }

    public void RefuseEncoding()
    {
        _refusedEncodings++;
    }

    public void Split(int runs, int values)
    {
        _splitRuns += runs;
        _splitValues += values;
    }

    public void RefuseSplit()
    {
        _refusedSplits++;
    }

    public IReadOnlyList<string> Statements()
    {
        var operators = (int)FormUse.Operator;

        return
        [
            $"{_nonlinear[operators]} of {_writtenCounts[operators]} rewritten operator sites carry a keyed nonlinear "
            + "term. The term is a key value factor that is zero only at the recovered values times a product over the "
            + $"operands. {_provedCount} chosen identities ({_provedNonlinear} keyed) agreed with the plain operator "
            + $"on every proof value at the believed key values. {_refusedCount} ({_refusedNonlinear} keyed) disagreed "
            + "and were refused",
            $"{_encoded} values are stored under a key value encoding and each was proved on sampled values at build "
            + $"time. {_refusedEncodings} encodings were refused",
            $"{_splitRuns} runs are written as two arms that leave their values under different key word "
            + $"encodings, {_splitValues} values encoded in each arm and decoded at the join by the arm that ran, "
            + $"{_refusedSplits} runs refused"
        ];
    }
}
