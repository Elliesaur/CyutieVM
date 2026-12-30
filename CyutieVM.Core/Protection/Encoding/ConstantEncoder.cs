using CyutieVM.Core.Crypto.Watermark;
using CyutieVM.Core.Values;
using CyutieVM.Core.Select;
using CyutieVM.Core.Select.Sets;
using CyutieVM.Core.Vm;

namespace CyutieVM.Core.Protection.Encoding;

/// <summary>Chooses an <see cref="IEncoding" /> per constant site and produces the inline decode.</summary>
internal sealed class ConstantEncoder
{
    private readonly IEncoding[] _encodings;
    private readonly KeySchedule _keys;
    private readonly RegisterLayout _layout;
    private readonly SetEncoder? _spelling;
    private readonly int _methodProgramIndex;

    private readonly long _pathValue;

    private int _ordinal;

    public ConstantEncoder(
        KeySchedule keys,
        int methodProgramIndex,
        RegisterLayout registers,
        long pathValue = 0,
        SetEncoder? spelling = null)
    {
        _keys = keys;
        _methodProgramIndex = methodProgramIndex;
        _pathValue = pathValue;
        _spelling = spelling;
        _layout = registers;
        _encodings = [new RotateAddEncoding(), new ComplementAddEncoding()];
    }

    public int DeclinedSites { get; private set; }

    private IReadOnlyList<Instruction> RecoverPathValue(byte destination, byte scratch)
    {
        var s = Operand.Reg(scratch);
        var held = Operand.Mem(_layout.FramePointer, MemoryMap.PathValueOffset);

        List<Instruction> reading = Isa.Move(_spelling, s, held) is { } overwrite
            ? [overwrite]
            : [Isa.Clear(s, Operand.Reg(_layout.Zero)), Isa.Add(s, held)];

        return
        [
            .. reading,
            Isa.Not(s),
            Isa.Add(s, Operand.Imm(Value.I64(1))),
            Isa.Add(Operand.Reg(destination), s)
        ];
    }

    /// <summary>
    ///     Returns the inline decode of a constant. A <c>null</c> result means that the literal stays plain.
    /// </summary>
    public IReadOnlyList<Instruction>? TryEncode(byte destination, byte? scratch, Value literal)
    {
        // Floats are encoded too. Value overlays its integer and its double at one offset.
        if (!BuildTimeLiterals.HasValue(literal))
        {
            DeclinedSites++;
            return null;
        }

        var site = new SiteId(_methodProgramIndex, _ordinal);
        var key = _keys.EncodingKey(site);

        var encoding = scratch is null
            ? new ComplementAddEncoding()
            : _encodings[key[0] % _encodings.Length];

        // The literal is offset by the value this frame was entered with and the decode subtracts it. This needs a free
        // scratch register.
        var bound = scratch is not null && _pathValue != 0;

        // Always an integer because the decode is integer arithmetic.
        var baked = Value.I64(unchecked(literal.AsI64() + (bound ? _pathValue : 0)));

        _ordinal++;

        var decode = new TermWriter(
                _layout, destination, scratch ?? destination, encoding.Encode(baked, key), _spelling)
            .Write(encoding.Decode(key));

        return bound ? [.. decode, .. RecoverPathValue(destination, scratch!.Value)] : decode;
    }
}
