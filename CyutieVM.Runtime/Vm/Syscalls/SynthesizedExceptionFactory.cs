using System.Runtime.ExceptionServices;

namespace CyutieVM.Core.Vm.Syscalls;

/// <summary>Builds the exception object for a fault that the backend raises without a <c>throw</c>.</summary>
public static class SynthesizedExceptionFactory
{
    /// <summary>The kind code that asks the service to raise the exception leaving the machine on the host.</summary>
    public const int RaiseOnHost = 64;

    /// <summary>
    ///     The kind code that asks the service for the raise mask of the exception that the second argument refers to.
    /// </summary>
    public const int RaiseMaskOf = 65;

    /// <summary>Registers the factory as the runtime's exception-materializing service.</summary>
    /// <param name="port">The boundary to register into.</param>
    /// <exception cref="ArgumentNullException">Occurs when <paramref name="port" /> is <c>null</c>.</exception>
    public static void RegisterInto(Port port)
    {
#if VMGUARDS
        if (port is null) throw new ArgumentNullException(nameof(port));
#endif

        port.Register(port.Numbering.MakeException, new Call(Materialize));
    }

    private static long Materialize(Port port, long[] arguments)
    {
        if (arguments[0] == RaiseMaskOf)
            return arguments.Length > 1
                   && port.IsHandle(arguments[1])
                   && port.Resolve(arguments[1]) is Exception held
                   && port.RaiseMaskFor(held) is { } mask
                ? mask
                : 0;

        if (arguments[0] == RaiseOnHost)
        {
            ThrowFromHandle(port, arguments.Length > 1 ? arguments[1] : 0);

            return 0;
        }

        return port.Intern(Create((SynthesizedFault)arguments[0]));
    }

    private static void ThrowFromHandle(Port port, long handle)
    {
        if (!port.IsHandle(handle) || port.Resolve(handle) is not Exception leaving) return;

        ExceptionDispatchInfo.Capture(leaving).Throw();
    }

    /// <summary>Raises the exception that a kind code identifies.</summary>
    /// <param name="kind">The fault to raise.</param>
    /// <exception cref="NotSupportedException">Occurs when the kind is not one of the declared faults.</exception>
    public static void Raise(int kind)
    {
        throw Create((SynthesizedFault)kind);
    }

    private static Exception Create(SynthesizedFault kind)
    {
        return kind switch
        {
            SynthesizedFault.DivideByZero => new DivideByZeroException(),
            SynthesizedFault.Overflow => new OverflowException(),
            SynthesizedFault.NullReference => new NullReferenceException(),
            SynthesizedFault.IndexOutOfRange => new IndexOutOfRangeException(),
            SynthesizedFault.InvalidCast => new InvalidCastException(),
            SynthesizedFault.OutOfMemory => new OutOfMemoryException(),
#if VMGUARDS
                _ => throw new NotSupportedException($"No exception is declared for synthesized fault {kind}.")
#else
            _ => throw new NotSupportedException()
#endif
        };
    }
}
