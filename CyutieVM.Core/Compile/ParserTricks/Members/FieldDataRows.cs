using AsmResolver.PE.DotNet.Metadata.Tables;

namespace CyutieVM.Core.Compile.ParserTricks.Members;

/// <summary>Finds the row for a field's data in a table that may have several for one field.</summary>
internal static class FieldDataRows
{
    /// <summary>Returns the position of the row the runtime takes or a negative number where there is none.</summary>
    public static int Find(MetadataTable<FieldRvaRow> rows, uint field)
    {
        return Find(rows.Count, at => rows[at].Field, field);
    }

    /// <summary>Returns the position the search of the runtime ends at in rows sorted by field.</summary>
    public static int Find(int count, Func<int, uint> fieldAt, uint field)
    {
        // Rows are counted from one as in the runtime. This decides the middle of an even number of them.
        var (low, high) = (1, count);
        while (low <= high)
        {
            var middle = (low + high) / 2;
            var found = fieldAt(middle - 1);
            if (found == field) return middle - 1;

            if (found < field) low = middle + 1;
            else high = middle - 1;
        }

        return -1;
    }
}
