using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Providers.Program;
using CyutieVM.Core.Generate.Providers.Store;

namespace CyutieVM.Core.Generate.Emit;

/// <summary>Substitutes for a driver in a reading whose subject is a program's material.</summary>
internal sealed class UnwrittenOperations : IOperationSink
{
    private readonly RecordClasses _classes;

    private UnwrittenOperations(RecordClasses classes)
    {
        _classes = classes;
    }

    public static UnwrittenOperations Instance { get; } = new(RecordClasses.Fixed);

    public void Write(int position)
    {
    }

    public void ReadInputs()
    {
    }

    public HostPlacement Placement(MeaningValue value)
    {
        if (value.Addressed is { } pointed)
            return new HostPlacement(_classes.Addressable, pointed);

        return value.Lifetime is LifetimeClass.Constant
            ? new HostPlacement(_classes.Immediate, value.Bits)
            : new HostPlacement(StoredClasses.Ordinal(value.Lifetime), value.Id);
    }

    public void RegisterRoutine(long position, ApiMethod runs)
    {
    }

    public void RegisterPositionRoutine(IReadOnlyCollection<long> positions, ApiMethod runs)
    {
    }

    public PathedArms? ReadPath(IEngineTarget target, IEnumerable<(long Number, int Start)> blocks)
    {
        return null;
    }
}
