using AsmResolver.PE.File;

namespace CyutieVM.Core.Front.AntiDebug;

/// <summary>Computes the size of a loaded image as the loader of the running image sees it.</summary>
internal static class ImageSpan
{
    public static ulong Of(PEFile file)
    {
        var last = file.Sections[^1].CreateHeader();

        return Math.Min(file.OptionalHeader.SizeOfImage, (ulong)last.PointerToRawData + last.SizeOfRawData);
    }

    /// <summary>Determines whether a section range lies inside the span by file offset and by address.</summary>
    public static bool Contains(PEFile file, PESection section, uint rva, ulong length)
    {
        var span = Of(file);

        return rva + length <= span && section.RvaToFileOffset(rva) + length <= span;
    }
}
