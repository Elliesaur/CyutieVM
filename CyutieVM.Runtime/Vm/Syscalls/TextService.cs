namespace CyutieVM.Core.Vm.Syscalls;

/// <summary>Copies text between a host string and a run of cells owned by this machine.</summary>
public static class TextService
{
    /// <summary>Registers the three host calls that move text.</summary>
    /// <param name="port">The boundary to register into.</param>
    /// <exception cref="ArgumentNullException">Occurs when <paramref name="port" /> is <c>null</c>.</exception>
    public static void RegisterInto(Port port)
    {
#if VMGUARDS
        if (port is null) throw new ArgumentNullException(nameof(port));
#endif

        port.Register(port.Numbering.TextLength, new Call(Length));
        port.RegisterRun(port.Numbering.TextOut, new RunCall(Out));
        port.RegisterRun(port.Numbering.TextIn, new RunCall(In));
    }

    private static long Length(Port port, long[] arguments)
    {
        return port.Resolve(arguments[0]) is string text ? text.Length : 0;
    }

    private static long Out(Port port, long[] arguments, long[] cells)
    {
        var text = new char[cells.Length];
        for (var i = 0; i < cells.Length; i++) text[i] = (char)cells[i];

        return port.Intern(new string(text));
    }

    private static long In(Port port, long[] arguments, long[] cells)
    {
        if (port.Resolve(arguments[2]) is not string text) return 0;

        var written = text.Length < cells.Length ? text.Length : cells.Length;
        for (var i = 0; i < written; i++) cells[i] = text[i];

        return written;
    }
}
