using CyutieVM.Core.Compile.Calls;
using CyutieVM.Core.Compile.Layout;
using CyutieVM.Core.Generate.Forms;

namespace CyutieVM.Core.Compile.Scheduling;

/// <summary>The geometry of one lowering. It records every place and size its compile requests.</summary>
internal sealed class ReadGeometry : IFormGeometry
{
    private readonly CallConvention? _convention;
    private readonly IFormGeometry _geometry;
    private readonly CompileReads _reads;
    private readonly Func<PassSources, StaticLayout> _statics;

    public ReadGeometry(
        CompileReads reads, IFormGeometry geometry, CallConvention? convention, Func<PassSources, StaticLayout> statics)
    {
        _reads = reads;
        _geometry = geometry;
        _convention = convention;
        _statics = statics;
    }

    public int TagOffset => Read(static geometry => geometry.TagOffset);

    public int BoxedValuePlace => Read(static geometry => geometry.BoxedValuePlace);

    public int BoxedSize => Read(static geometry => geometry.BoxedSize);

    public int TypedRefPointerPlace => Read(static geometry => geometry.TypedRefPointerPlace);

    public int TypedRefTokenPlace => Read(static geometry => geometry.TypedRefTokenPlace);

    public int TypedRefSize => Read(static geometry => geometry.TypedRefSize);

    public int RaiseMaskPlace => Read(static geometry => geometry.RaiseMaskPlace);

    public int ArrayLengthPlace => Read(static geometry => geometry.ArrayLengthPlace);

    public int ArrayElementBase => Read(static geometry => geometry.ArrayElementBase);

    public int HeapCursorCell => Read(static geometry => geometry.HeapCursorCell);

    public int HeapLimitCell => Read(static geometry => geometry.HeapLimitCell);

    public int ConstantClassOrigin => Read(static geometry => geometry.ConstantClassOrigin);

    public int SpillSlots => Read(static geometry => geometry.SpillSlots);

    public int SpillBasePlace => Read(static geometry => geometry.SpillBasePlace);

    public long KeyOf(int type)
    {
        return _geometry.KeyOf(type);
    }

    public bool HasQuestions => _geometry.HasQuestions;

    public IReadOnlyCollection<long> Tags => _geometry.Tags;

    public long TagFor(int type)
    {
        return _geometry.TagFor(type);
    }

    public TypeQuestion? QuestionFor(IReadOnlyList<int> types)
    {
        return _geometry.QuestionFor(types);
    }

    public int DispatchPlace(int slot)
    {
        return Read(geometry => geometry.DispatchPlace(slot));
    }

    private int Read(Func<IFormGeometry, int> member)
    {
        var convention = _convention;
        var statics = _statics;

        return _reads.Read(sources => member(sources.Engine.GeometryOf(statics(sources), convention, null)));
    }
}
