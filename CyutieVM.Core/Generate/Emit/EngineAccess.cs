using AsmResolver.PE.DotNet.Metadata.Tables;

namespace CyutieVM.Core.Generate.Emit;

/// <summary>Defines the accessibility of every member an emitted engine declares.</summary>
internal static class EngineAccess
{
    public const MethodAttributes Member = MethodAttributes.Assembly | MethodAttributes.Static;

    public const FieldAttributes Field = FieldAttributes.Assembly | FieldAttributes.Static;
}
