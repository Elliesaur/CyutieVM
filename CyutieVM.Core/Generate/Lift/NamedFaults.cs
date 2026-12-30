using CyutieVM.Core.Front.ExceptionHandling;
using CyutieVM.Core.Generate.Requirements;
using CyutieVM.Core.Vm;

namespace CyutieVM.Core.Generate.Lift;

internal static class NamedFaults
{
    private const string AnyThrown = "System.Object";

    public static int Raised(SynthesizedFault kind, FaultChains chains)
    {
        return Named(chains, kind switch
        {
            SynthesizedFault.DivideByZero => "System.DivideByZeroException",
            SynthesizedFault.Overflow => "System.OverflowException",
            SynthesizedFault.NullReference => "System.NullReferenceException",
            SynthesizedFault.IndexOutOfRange => "System.IndexOutOfRangeException",
            SynthesizedFault.InvalidCast => "System.InvalidCastException",
            SynthesizedFault.OutOfMemory => "System.OutOfMemoryException",
            _ => throw new MeaningLiftRefusal(
                $"The fault kind {(int)kind} that the backend raises is not an exception of the host.")
        });
    }

    public static int Accepting(EhHandler handler, FaultChains chains)
    {
        if (handler.Kind is HandlerKind.Fault)
            throw new MeaningLiftRefusal(
                "The lift does not support this fault clause. The activation must run it when an unwind passes and the "
                + "lift cannot express a required run in an extent that a leave can exit.");

        if (handler.Kind is HandlerKind.Filter) return chains.Root;

        if (handler.Kind is not HandlerKind.Catch)
            throw new MeaningLiftRefusal(
                $"A {handler.Kind} clause is neither a typed catch nor a filter and the lift does not support it.");

        var clause = handler.CatchType?.FullName
                     ?? throw new MeaningLiftRefusal(
                         "A typed catch names the one fault it accepts and this one names none.");

        // A catch of System.Object takes the root of the chains. Every fault the engine raises passes through it.
        if (clause == AnyThrown) return chains.Root;

        return chains.NameOf(clause)
               ?? throw new MeaningLiftRefusal(
                   $"The chains this build uses have no name for '{clause}' that a receiver accepts. The receiver "
                   + "would accept every fault or none.");
    }

    public static int Raising(string thrown, FaultChains chains)
    {
        return Named(chains, thrown);
    }

    private static int Named(FaultChains chains, string thrown)
    {
        return chains.NameOf(thrown)
               ?? throw new MeaningLiftRefusal(
                   $"A raise names '{thrown}' and the chains this build names hold no name for it.");
    }
}
