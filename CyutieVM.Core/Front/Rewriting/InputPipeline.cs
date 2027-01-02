using CyutieVM.Core.Front.Arrays;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Front.Generics;
using CyutieVM.Core.Front.Structs;
using CyutieVM.Core.Front.Text;

namespace CyutieVM.Core.Front.Rewriting;

internal static class InputPipeline
{
    /// <summary>
    ///     Returns the first rewrites of the program as written. Strings are read as runs to avoid a host call per
    ///     character.
    /// </summary>
    public static IReadOnlyList<IInputRewrite> Early()
    {
        return
        [
            new VolatileFieldRewrite(),
            new StaticFieldOpcodeRewrite(),
            new FrameworkConstantRewrite(),
            new FaultBaseRewrite(),
            new EnumParseRewrite(),

            // Generic enum value reads are rewritten once the type argument is known.
            new EnumMembersRewrite(),
            new SpanOverloadRewrite(),
            new FrameworkRoutineRewrite(),
            new OwnArrayRewrite(),
            new ListSpanRewrite(),
            new ReadOnlyWrapperRewrite(),
            new StructTypeRewrite(),
            new MemberwiseCloneRewrite(),
            new FrameworkOutRewrite(),
            new MonitorEnterRewrite(),
            new LockScopeRewrite(),
            new FormatConcatRewrite(),

            // Interpolation must be lowered before strings become runs. One in a generic body waits for its
            // instantiation.
            new BuilderInterpolationRewrite(),
            new InterpolatedStringRewrite(lowersGeneric: false),
            new StringRunRewrite()
        ];
    }

    /// <summary>
    ///     Returns the rewrites that prepare the program for compilation. Each compile needs a new list because
    ///     rewrites keep state.
    /// </summary>
    public static IReadOnlyList<IInputRewrite> Main()
    {
        var interfaceStructs = new InterfaceStructRewrite();

        return
        [
            // Every rewrite below needs members referred to through the module's own assembly to be its own.
            new OwnReferencesRewrite(),

            new InlineArrayRewrite(),

            // No frame bounds this loop.
            new TailRecursionRewrite(),

            // Structs compared through a default comparer need their equality before the comparer is replaced.
            new ValueEqualityRewrite(),

            // A list over an interface is replaced only when every element is an object.
            interfaceStructs,

            // The owned span that replaces the framework's can only view an array.
            new SpanAllocationRewrite(),
            new SpanCrossingRewrite(),
            // Object arrays must be the host's before the cloner rebuilds element types.
            new CovariantArrayRewrite(),
            new ObjectArrayRewrite(),
            // A grid declares reading and writing a cell but not taking its address.
            new GridAddressRewrite(),
            // Value types, value tuples and two dimensional arrays become cloned or owned types.
            new ConstructedTypeRewrite(),

            // The rewrites below need the concrete bodies of the program's generic methods.
            new GenericMethodRewrite(),

            // Clones made over object create object arrays that must be made the host's again.
            new ObjectArrayRewrite(),
            new ValueNullTestRewrite(),

            // Constrained calls to static interface members are resolved now that the type is concrete.
            new StaticAbstractCallRewrite(),

            // The split below sends calls through a module list to the engine's array.
            new ArrayListingRewrite(),

            // The clones of generic structs are boxed too and the split below counts the classes this adds.
            interfaceStructs,

            // A call through a framework interface may reach a program object or a host one and is split by a type
            // test.
            new InterfaceCallSplitRewrite(),

            // This must follow the constructed types because a generic member is never copied.
            new HostCallCopyRewrite(),

            // A delegate over a struct method targets a class with a copy of the struct because a box is an address.
            new StructMethodDelegateRewrite(),

            // A delegate call cannot supply the return buffer of a struct wider than a cell.
            new StructReturnDelegateRewrite(),

            new StructDupRewrite(),

            new ArgumentStructCopyRewrite(),

            // A framework struct enumerator is boxed behind its interface to keep foreach from taking a local's
            // address.
            new EnumeratorRewrite(),

            // The host boxes a framework value changed in place. Reads by value must copy it.
            new HeldValueCopyRewrite(),

            // A box must be made where the local is read and not where it is consumed.
            new BoxedTextRewrite(),
            new BoxOperandRewrite(),
            new StackedBoxRewrite(),

            // A constant is never requested from the host.
            new FrameworkConstantRewrite(),

            // These three must be last because every host run method is added through their shims.
            new FrameworkBaseCallRewrite(),
            new OutCallRewrite(),
            new FrameworkFieldRewrite()
        ];
    }

    /// <summary>Returns the rewrites that turn code the engine cannot run into a form it can.</summary>
    public static IReadOnlyList<IInputRewrite> Normalize()
    {
        return
        [
            new TypeNameLookupRewrite(),
            new ActivatorRewrite(),
            new EnumMembersRewrite(),

            // A combined delegate becomes program code and the engine decides nothing about a list at run time.
            new DelegateChainSynthesis(),

            // Constrained calls on a program value type with the method become direct calls.
            new InterpolatedStringRewrite(lowersGeneric: true),
            new OwnEnumRewrite(),
            new ConstrainedValueCallRewrite(),
            new InPlaceConstructionRewrite(),
            new TypeNameRewrite(),
            new OwnObjectTextRewrite(),
            new ConditionalPrintRewrite(),

            // A static target gets an instance wrapper because a delegate cannot store it. The wrappers go on the
            // context to restore targets in bodies this compile does not take.
            new StaticDelegateTargetRewrite(),
            new HostReceiverDelegateRewrite(),
            new DelegateCastRewrite(),

            new DigitRoutineSynthesis(),
            new ArrayMarshalSynthesis(),
            new ArrayLiteralSynthesis(),

            new UncopiedArrays(),

            // This runs after every routine above because one can loop from its first instruction.
            new EntryHeadRewrite(),
            new FilterStackRewrite(),
            new HandlerSpillRewrite(),

            // The spill below keeps the merged unboxed value in a local.
            new EnumUnboxSplitRewrite(),
            new BodySpillRewrite(),
            new RethrowRewrite(),
            new TypeofHostRewrite(),

            // Holder classes must be fixed before wrapping because every member the host can reach on a holder is an
            // entry. Host only fields are read first.
            new HostFieldRewrite(),
            new HostDelegatesRewrite(),
            new HostObjectsRewrite(),
            new HeldTypeofRewrite()
        ];
    }

    /// <summary>Returns the handler rewrites. They run after every state machine is a class.</summary>
    public static IReadOnlyList<IInputRewrite> Handlers()
    {
        return
        [
            // A fault clause is rewritten as a finally with a flag set by its ordinary exits.
            new FaultClauseRewrite(),

            new FinallyArgumentsRewrite(),

            // This must be last because the copies of code and the rewrites above add branches.
            new TryHeadRewrite()
        ];
    }

    public static void Run(IReadOnlyList<IInputRewrite> rewrites, RewriteContext context)
    {
        foreach (var rewrite in rewrites.Where(rewrite => rewrite.IsEnabled(context))) rewrite.Apply(context);
    }
}
