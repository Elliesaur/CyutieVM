using System.Reflection.Metadata;
using System.Runtime.InteropServices;

namespace CyutieVM.Core.Vm;

public static unsafe partial class CompilerWatch
{
    private const string WindowsRuntime = "coreclr.dll";

    private const string WindowsJit = "clrjit.dll";

    private static ulong FindOnWindows()
    {
        var maps = new ProcessMaps();
        var runtime = maps.FindLibrary(WindowsRuntime);
        var jit = maps.FindLibrary(WindowsJit);

        // A program that contains the runtime itself has no runtime library to check.
        if (runtime < 0 || jit < 0) return 0;

        var library = (nint)maps.StartOf(jit);
        if (!NativeLibrary.TryGetExport(library, JitEntry, out var export)) return 1;

        var framework = FolderOf(maps.NameOf(runtime));
        var leads = LeadsTo(maps, framework, FolderOf(Environment.SystemDirectory));
        var found = IsReplaced(maps) ? 1UL : 0;
        for (var piece = 0; piece < maps.Count; piece++)
            if (maps.OffsetOf(piece) == 0 && ProcessMaps.IsIn(maps.NameOf(piece), framework)
                                          && IsAltered(maps, piece, leads))
                found++;

        // The compiler's tables are checked last to give little time to code that waits for the files to be read.
        return found + CountMoved(maps, runtime, jit, library, ((delegate* unmanaged<nint>)export)());
    }

    // The metadata of the program must be in its file where the loader mapped it.
    private static bool IsReplaced(ProcessMaps maps)
    {
        return !typeof(CompilerWatch).Assembly.TryGetRawMetadata(out var metadata, out _)
               || !ProcessMaps.IsOnDisk(maps.NameAtAddress((long)metadata));
    }

    // Marks the pieces of memory that belong to a library of the framework or of Windows.
    private static bool[] LeadsTo(ProcessMaps maps, string framework, string system)
    {
        var leads = new bool[maps.Count];
        for (var piece = 0; piece < maps.Count; piece++)
            leads[piece] = ProcessMaps.IsIn(maps.NameOf(piece), framework)
                           || ProcessMaps.IsIn(maps.NameOf(piece), system);

        return leads;
    }

    // Nothing writes to the code of the runtime and framework and its imports lead only to them or to Windows. The file
    // of a loaded library does not change.
    private static bool IsAltered(ProcessMaps maps, int library, bool[] leads)
    {
        try
        {
            using var opened = File.OpenHandle(maps.NameOf(library));
            var file = new ModuleFile(opened);
            var start = maps.StartOf(library);
            if (!file.HasCode) return false;
            if (!file.HasCodeAt(start) || HasCopiedCode(maps, library)) return true;
            if (file.IsManaged) return false;

            foreach (var place in file.ListImports())
            {
                var piece = maps.Find(*(long*)(start + place));
                if (piece < 0 || !leads[piece]) return true;
            }

            return false;
        }
        catch (IOException)
        {
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            return true;
        }
    }

    private static bool HasCopiedCode(ProcessMaps maps, int library)
    {
        for (var piece = library; piece < maps.Count && maps.NameOf(piece) == maps.NameOf(library); piece++)
            if (maps.Allows(piece, 'x') && SharedPages.IsCopied(maps.StartOf(piece), maps.EndOf(piece)))
                return true;

        return false;
    }

    private static List<(long Start, long End)> ListSections(ProcessMaps maps, int library)
    {
        List<(long Start, long End)> written = [];
        for (var piece = library; piece < maps.Count && maps.NameOf(piece) == maps.NameOf(library); piece++)
            if (maps.Allows(piece, 'w'))
                written.Add((maps.StartOf(piece), maps.EndOf(piece)));

        return written;
    }

    private static string FolderOf(string path)
    {
        return Path.GetDirectoryName(path) + '\\';
    }
}
