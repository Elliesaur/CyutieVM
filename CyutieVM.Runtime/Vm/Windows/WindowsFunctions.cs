using System.Runtime.InteropServices;

namespace CyutieVM.Core.Vm;

/// <summary>Finds the functions of Windows that the engine calls.</summary>
public static class WindowsFunctions
{
    private const string Library = "kernel32.dll";

    /// <summary>Returns the address of a function.</summary>
    /// <exception cref="IOException">Occurs when Windows has none of that name.</exception>
    public static nint Find(string name)
    {
        if (!NativeLibrary.TryLoad(Library, out var library)
            || !NativeLibrary.TryGetExport(library, name, out var export))
            throw new IOException();

        return export;
    }
}
