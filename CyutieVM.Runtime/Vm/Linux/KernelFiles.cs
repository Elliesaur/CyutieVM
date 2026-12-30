namespace CyutieVM.Core.Vm;

/// <summary>Reads what the kernel of Linux says about a process in files.</summary>
public static class KernelFiles
{
    /// <summary>Returns the text of a file or an empty string if it cannot be read.</summary>
    public static string ReadText(string path)
    {
        try
        {
            return File.ReadAllText(path);
        }
        catch (Exception)
        {
            return string.Empty;
        }
    }
}
