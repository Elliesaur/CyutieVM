using AsmResolver;
using AsmResolver.DotNet;
using AsmResolver.PE.DotNet.Metadata.Tables;

namespace CyutieVM.Core.Generate.Emit.Keys;

internal static class ReadingFields
{
    /// <summary>Declares a field that keeps the number of a reading once it is made.</summary>
    public static FieldDefinition Known(IlTarget target)
    {
        var known = new FieldDefinition(
            target.NextName(), EngineAccess.Field, target.Holder.DeclaringModule!.CorLibTypeFactory.Int64);
        target.Holder.Fields.Add(known);

        return known;
    }

    public static FieldDefinition Address(IlTarget target)
    {
        var address = new FieldDefinition(
            target.NextName(), EngineAccess.Field, target.Holder.DeclaringModule!.CorLibTypeFactory.IntPtr);
        target.Holder.Fields.Add(address);

        return address;
    }

    /// <summary>Declares an eight byte data field for the image writer to fill.</summary>
    public static FieldDefinition Record(IlTarget target)
    {
        var record = new FieldDefinition(
            target.NextName(),
            EngineAccess.Field | FieldAttributes.HasFieldRva,
            target.Holder.DeclaringModule!.CorLibTypeFactory.Int64)
        {
            FieldRva = new DataSegment(new byte[sizeof(ulong)])
        };
        target.Holder.Fields.Add(record);

        return record;
    }
}
