using AsmResolver.DotNet;
using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Generate.Emit;

/// <summary>
/// Names the entry through which a raise reaches the object that one value of this engine's table names.
/// </summary>
internal static class FaultObject
{
    public const string Named = "fault-object";

    public static ApiMethod Shaped { get; } =
        new(Named, true, MeaningType.Reference, [WordMasks.Word]);

    public static ApiMethod Declare(IEngineTarget target)
    {
        return target.DeclareHostCall(Named, Shaped.Result, Shaped.Parameters);
    }

    public static MethodDefinition SupplyTo(IlTarget target)
    {
        var side = target.Handles.Resolves;
        target.Supply(Named, side);

        return side;
    }
}
