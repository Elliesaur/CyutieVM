namespace CyutieVM.Core.Vm.Syscalls;

/// <summary>Decides which caller runs a guarded type's initializer and makes every other caller wait for it.</summary>
public static class TypeInitializerService
{
    /// <summary>Registers the service as the runtime's once-only type-initializer gate.</summary>
    /// <param name="port">The boundary to register into.</param>
    /// <exception cref="ArgumentNullException">Occurs when <paramref name="port" /> is <c>null</c>.</exception>
    public static void RegisterInto(Port port)
    {
#if VMGUARDS
        if (port is null) throw new ArgumentNullException(nameof(port));
#endif

        port.Register(port.Numbering.TypeInitializerOnce, new Call(Perform));
    }

    private static long Perform(Port port, long[] arguments)
    {
        var op = (TypeInitializerOp)arguments[0];
        var guard = arguments[1];

        switch (op)
        {
            case TypeInitializerOp.Begin:
                return port.Claim(guard) ? 1 : 0;

            case TypeInitializerOp.End:
                port.Complete(guard);
                return 0;

            case TypeInitializerOp.Draw:
                return Environment.TickCount64;

            default:
#if VMGUARDS
                    throw new NotSupportedException(
                        $"Type initializer operation code {(int)op} is outside the set this service "
                        + "performs. The compiler and this service disagree.");
#else
                return 0;
#endif
        }
    }
}
