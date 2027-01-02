using CyutieVM.Core.Compile.Calls;
using CyutieVM.Core.Compile.Layout;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Forms;

internal sealed class FormGeometry : IFormGeometry
{
    private readonly StaticLayout _statics;
    private readonly CallConvention? _convention;
    private readonly ulong _seed;
    private readonly IIdentityForm? _identity;
    private readonly IdentityRegister? _numbering;
    private readonly FormParameters _distinguishing = FormParameters.None;
    private readonly int _heapCells;

    public FormGeometry(
        FormDescription description,
        StaticLayout statics,
        ulong seed,
        CallConvention? convention,
        IdentityRegister? numbering = null,
        int heapCells = 0)
    {
        if (heapCells < 0)
            throw new ArgumentOutOfRangeException(nameof(heapCells), heapCells, "A heap grows by nothing or more.");

        _statics = statics;
        _seed = seed;
        _convention = convention;
        _heapCells = heapCells;

        description.Of(Requirement.ExtentAndLifetime);
        description.Of(Requirement.Store);

        if (numbering is null || !description.Set.Needs(Requirement.Identity)) return;

        var chosen = description.Of(Requirement.Identity);
        _identity = FormCatalog.ProviderOf(chosen) as IIdentityForm
                    ?? throw new FormCompositionException(
                        $"The Identity form '{chosen.Form}' that this description chose makes no distinction between "
                        + "types. An instance has no value to store for a type test.");

        _numbering = numbering;
        _distinguishing = chosen.Parameters;
    }

    public int TagOffset => ObjectLayout.OpaqueKeyOffset;

    public int BoxedValuePlace => TagOffset + 1;

    public int BoxedSize => BoxedValuePlace + 1;

    public int TypedRefPointerPlace => ObjectLayout.TypedRefPointerOffset;

    public int TypedRefTokenPlace => ObjectLayout.TypedRefTokenOffset;

    public int TypedRefSize => ObjectLayout.TypedRefSize;

    public int RaiseMaskPlace => ObjectLayout.RaiseMaskOffset;

    public int ArrayLengthPlace => ObjectLayout.ArrayLengthOffset;

    public int ArrayElementBase => ObjectLayout.ArrayElementBase;

    public int HeapCursorCell => _statics.Memory.HeapCursorCell;

    public int HeapLimitCell => _statics.Memory.HeapLimitCell;

    public int ConstantClassOrigin => _statics.Memory.DefaultCells + _statics.TotalCells + _heapCells;

    public int SpillSlots => Framed().SpillSlotCount;

    public int SpillBasePlace => Framed().SpillBaseOffset;

    public bool HasQuestions => _numbering?.Tags is not null;

    public IReadOnlyCollection<long> Tags => _numbering is null ? [] : [.. _numbering.Types.Values.Select(TagFor)];

    public long KeyOf(int type)
    {
        return _identity is null
            ? ObjectLayout.OpaqueKeyFor(type, _seed)
            : _numbering!.Tags?.KeyOf(type, Numbered(type)) ?? _identity.KeyOf(Numbered(type), _distinguishing);
    }

    public long TagFor(int type)
    {
        return _identity is null
            ? ObjectLayout.OpaqueKeyFor(type, _seed)
            : _numbering!.Tags?.TagFor(type, Numbered(type)) ?? _identity.TagFor(Numbered(type), _distinguishing);
    }

    public TypeQuestion? QuestionFor(IReadOnlyList<int> types)
    {
        if (_numbering?.Tags is not { } tags) return null;

        return types is [var only] ? tags.QuestionFor(Numbered(only)) : tags.QuestionFor(types);
    }

    public int DispatchPlace(int slot)
    {
        return ObjectLayout.DispatchSlotOffset(slot);
    }

    private int Numbered(int type)
    {
        return _numbering?.NumberOf(type)
               ?? throw new InvalidOperationException(
                   "This geometry needs a type's key from an Identity form but the types this build uses have no "
                   + "numbering.");
    }

    private CallConvention Framed()
    {
        return _convention
               ?? throw new InvalidOperationException(
                   "This lowering was given no calling convention. No frame band is defined and a location in one "
                   + "cannot be resolved.");
    }
}
