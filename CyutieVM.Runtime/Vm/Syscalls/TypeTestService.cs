namespace CyutieVM.Core.Vm.Syscalls;

/// <summary>
///     Provides the framework type operations that only the host can perform: an instance test, a box and an array.
/// </summary>
public static class TypeTestService
{
    /// <summary>Registers the service as the runtime's framework type test.</summary>
    /// <param name="port">The boundary to register into.</param>
    /// <param name="types">The framework types this program tests against by index.</param>
    /// <exception cref="ArgumentNullException">Occurs when either argument is <c>null</c>.</exception>
    public static void RegisterInto(Port port, Type[] types)
    {
#if VMGUARDS
        if (port is null) throw new ArgumentNullException(nameof(port));
        if (types is null) throw new ArgumentNullException(nameof(types));
#endif

        port.Bind(types);
        port.Register(port.Numbering.TypeTest, new Call(Test));
        port.Register(port.Numbering.BoxFramework, new Call(Box));
        port.Register(port.Numbering.MakeArray, new Call(MakeArray));
    }

    private static long Test(Port port, long[] arguments)
    {
        var index = (int)arguments[0];
#if VMGUARDS
            if (index < 0 || index >= port.Types.Count)
                throw new NotSupportedException(
                    $"Type index {index} is not a type of this program. The compiler and "
                    + "this host disagree about the table.");
#endif

        var reference = arguments[1];

        if (reference == port.Numbering.NullHandle) return 0;

        // A pointer refers to a dissolved object of a type this program declares. The compiler emits this call only if
        // no such type is assignable to the target.
        if (!port.IsHandle(reference)) return 0;

        return port.Types[index].IsInstanceOfType(port.Resolve(reference)) ? 1 : 0;
    }

    private static long Box(Port port, long[] arguments)
    {
        var index = (int)arguments[0];
#if VMGUARDS
            if (index < 0 || index >= port.Types.Count)
                throw new NotSupportedException(
                    $"Type index {index} is not a type of this program. The compiler and "
                    + "this host disagree about the table.");
#endif

        var declared = port.Types[index];

        return arguments[2] == (long)BoxOp.Read
            ? Port.Out(port.Resolve(arguments[1]), declared, port)
            : port.Intern(Port.In(port, arguments[1], declared)!);
    }

    private static long MakeArray(Port port, long[] arguments)
    {
        var index = (int)arguments[0];
#if VMGUARDS
            if (index < 0 || index >= port.Types.Count)
                throw new NotSupportedException(
                    $"Type index {index} is not a type of this program. The compiler and "
                    + "this host disagree about the table.");
#endif

        var element = port.Types[index];
        var length = (int)arguments[1];
        var made = Array.CreateInstance(element, length);

        for (var i = 0; i < length; i++)
            made.SetValue(Port.In(port, arguments[2 + i], element), i);

        return port.Intern(made);
    }
}
