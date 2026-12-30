namespace CyutieVM.Core.Vm.Syscalls;

/// <summary>Registers every host call a virtualized program reaches that is not an external.</summary>
public static class ServiceSet
{
    /// <summary>Registers the runtime's own services onto a boundary.</summary>
    /// <param name="port">The boundary to register into.</param>
    /// <param name="types">The framework types this program tests and boxes against by index.</param>
    /// <exception cref="ArgumentNullException">Occurs when either argument is <c>null</c>.</exception>
    public static void Bind(Port port, Type[] types)
    {
#if VMGUARDS
        if (port is null) throw new ArgumentNullException(nameof(port));
        if (types is null) throw new ArgumentNullException(nameof(types));
#endif

        SynthesizedExceptionFactory.RegisterInto(port);
        FloatService.RegisterInto(port);
        TypeInitializerService.RegisterInto(port);
        TypeTestService.RegisterInto(port, types);
        TextService.RegisterInto(port);
    }
}
