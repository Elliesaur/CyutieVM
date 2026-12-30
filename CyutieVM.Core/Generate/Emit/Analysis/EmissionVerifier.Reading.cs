using AsmResolver.DotNet;

namespace CyutieVM.Core.Generate.Emit.Analysis;

internal static partial class EmissionVerifier
{
    /// <summary>
    /// Returns <c>null</c> for a malformed body and otherwise the stack contents before each instruction.
    /// </summary>
    public static StackReading? Read(MethodDefinition method)
    {
        if (method.CilMethodBody is not { } body) return null;

        body.Instructions.CalculateOffsets();

        try
        {
            return VerifyControl(method, body);
        }
        catch (Exception malformed) when (malformed is EmissionException or InvalidOperationException
                                              or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    private static StackWidth Width(StackKind kind)
    {
        return kind switch
        {
            StackKind.Int32 => StackWidth.Narrow,
            StackKind.Int64 => StackWidth.Wide,
            _ => StackWidth.Other
        };
    }
}
