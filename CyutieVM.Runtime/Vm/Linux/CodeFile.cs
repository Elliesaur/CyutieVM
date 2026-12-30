using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace CyutieVM.Core.Vm;

/// <summary>
///     Represents the memory file the runtime compiles into. The kernel is asked to record anybody else who accesses
///     it.
/// </summary>
public sealed unsafe class CodeFile
{
    private const string StandardLibrary = "libc.so.6";

    private const string Controls = "fcntl";

    private const string Allows = "fchmod";

    private const string Creates = "memfd_create";

    private const string Starts = "inotify_init1";

    private const string Adds = "inotify_add_watch";

    private const string Reads = "read";

    private const string Opened = "/proc/self/fd";
    private const string Memory = "/proc/self/mem";

    /// <summary>
    ///     The fcntl commands for the signal and lease of a file. A read lease is refused while somebody has the file
    ///     open to write and it ends when somebody opens it so.
    /// </summary>
    private const int SetSignal = 10;
    private const int SetLease = 1024;
    private const int GetLease = 1025;
    private const int ToRead = 0;

    /// <summary>A signal that does nothing where nobody waits for it.</summary>
    private const int Quiet = 23;

    /// <summary>The permissions a file of this kind starts with.</summary>
    private const uint Rights = 0x1FF;

    /// <summary>Flags for a nonblocking event list that no other program inherits.</summary>
    private const int AtOnce = 0x800;
    private const int Alone = 0x80000;

    /// <summary>The events watched. This process raises one itself to check that it still receives them.</summary>
    private const int Written = 2;
    private const int Changed = 4;
    private const int ClosedByWriter = 8;

    /// <summary>The size of an event in integers and the index of its kind.</summary>
    private const int EventSize = 4;
    private const int KindAt = 1;

    /// <summary>The most events read at once.</summary>
    private const int Most = 64;

    private static CodeFile? _only;

    private readonly List<int> _leased = [];

    private nint _controls;
    private nint _allows;
    private nint _reads;

    /// <summary>One of the watched files. It is negative if no events are received.</summary>
    private int _heard = -1;

    private int _events;

    /// <summary>Keeps the memory file open because the kernel may drop a watch on a file nobody has open.</summary>
    private SafeFileHandle? _memory;

    private bool _isStarted;

    /// <summary>Stays true once somebody has accessed the file.</summary>
    private bool _isTouched;

    /// <summary>
    ///     Determines whether anybody else has opened the file to write or written to it or to the memory of this
    ///     process since the first look. Returns <c>false</c> if the kernel does not report it.
    /// </summary>
    /// <param name="maps">The memory of this process.</param>
    public static bool IsTouched(ProcessMaps maps)
    {
        var only = _only ?? Interlocked.CompareExchange(ref _only, new CodeFile(), null) ?? _only;
        lock (only) return only.Look(maps);
    }

    private bool Look(ProcessMaps maps)
    {
        if (!_isStarted)
        {
            _isStarted = true;
            if (NativeLibrary.TryLoad(StandardLibrary, out var library)) Start(library, ListFiles(maps));
        }

        foreach (var file in _leased)
            if (Control(file, GetLease, 0) != ToRead)
                _isTouched = true;

        if (_heard >= 0 && !Hears(_heard)) _isTouched = true;

        return _isTouched;
    }

    // Only the name tells the runtime's code file apart from other memory files.
    private static List<int> ListFiles(ProcessMaps maps)
    {
        List<string> names = [];
        for (var piece = 0; piece < maps.Count; piece++)
            if (maps.Allows(piece, 'x') && ProcessMaps.IsFile(maps.NameOf(piece))
                                        && !ProcessMaps.IsOnDisk(maps.NameOf(piece)))
                names.Add(maps.NameOf(piece));

        List<int> files = [];
        foreach (var path in Directory.GetFileSystemEntries(Opened))
            if (names.Contains(LeadsTo(path)))
                files.Add(int.Parse(Path.GetFileName(path)));

        return files;
    }

    private static string LeadsTo(string path)
    {
        try
        {
            return File.ResolveLinkTarget(path, false)?.FullName ?? string.Empty;
        }
        catch (IOException)
        {
            // Another thread closed it since.
            return string.Empty;
        }
        catch (UnauthorizedAccessException)
        {
            return string.Empty;
        }
    }

    private static string PathOf(int file)
    {
        return Path.Combine(Opened, file.ToString());
    }

    private void Start(nint library, List<int> files)
    {
        _controls = NativeLibrary.GetExport(library, Controls);
        _allows = NativeLibrary.GetExport(library, Allows);
        _reads = NativeLibrary.GetExport(library, Reads);
        foreach (var file in files)
        {
            // Only the owner of a file is told about it.
            if (!Touch(file)) return;

            if (Lease(file)) _leased.Add(file);
            else if (GivesLeases(library)) _isTouched = true;
        }

        if (files.Count > 0) Hear(library, files);
    }

    // The signal is set first because the default one ends the process.
    private bool Lease(int file)
    {
        return Control(file, SetSignal, Quiet) == 0 && Control(file, SetLease, ToRead) == 0;
    }

    // A new private file shows whether this system gives leases at all.
    private bool GivesLeases(nint library)
    {
        byte name = 0;
        var create = (delegate* unmanaged<byte*, uint, int>)NativeLibrary.GetExport(library, Creates);
        using var made = new SafeFileHandle(create(&name, 1), true);

        return !made.IsInvalid && Lease((int)made.DangerousGetHandle());
    }

    private void Hear(nint library, List<int> files)
    {
        var start = (delegate* unmanaged<int, int>)NativeLibrary.GetExport(library, Starts);
        _events = start(AtOnce | Alone);
        if (_events < 0) return;

        foreach (var file in files) Add(library, PathOf(file), Written | Changed | ClosedByWriter);
        try
        {
            _memory = File.OpenHandle(Memory, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            Add(library, Memory, Written);
        }
        catch (IOException)
        {
            // The code file is still watched.
        }
        catch (UnauthorizedAccessException)
        {
            // The same goes for memory that may not be read.
        }

        // Some systems say nothing about such files.
        if (Hears(files[0])) _heard = files[0];
    }

    private void Add(nint library, string path, int kinds)
    {
        var add = (delegate* unmanaged<int, nint, int, int>)NativeLibrary.GetExport(library, Adds);
        var name = Marshal.StringToCoTaskMemUTF8(path);
        add(_events, name, kinds);
        Marshal.FreeCoTaskMem(name);
    }

    // Determines whether the kernel reports events on a file and records what others did.
    private bool Hears(int file)
    {
        Touch(file);
        var read = (delegate* unmanaged<int, int*, nint, nint>)_reads;
        var held = stackalloc int[Most * EventSize];
        var isHeard = false;
        for (;;)
        {
            var count = (int)read(_events, held, Most * EventSize * sizeof(int)) / sizeof(int);
            if (count <= 0) return isHeard;

            for (var at = 0; at < count; at += EventSize)
                if (held[at + KindAt] == Changed) isHeard = true;
                else _isTouched = true;
        }
    }

    // Setting the rights a file already has changes nothing and still raises an event.
    private bool Touch(int file)
    {
        return ((delegate* unmanaged<int, uint, int>)_allows)(file, Rights) == 0;
    }

    private int Control(int file, int what, long with)
    {
        return ((delegate* unmanaged<int, int, long, int>)_controls)(file, what, with);
    }
}
