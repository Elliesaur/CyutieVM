using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using CyutieVM.Core.Front.Metadata;
using CyutieVM.Core.Front.Reflection;

namespace CyutieVM.Core.Compile;

/// <summary>Determines why a module's code may run on two threads at once.</summary>
internal static class ConcurrentEntry
{
    private const string Concurrent = "System.Collections.Concurrent.";
    private const string StateMachine = "System.Runtime.CompilerServices.IAsyncStateMachine";

    private static readonly Dictionary<string, string[]?> StartingMembers = new(StringComparer.Ordinal)
    {
        ["System.Threading.Thread"] = [".ctor", "Start", "UnsafeStart"],
        ["System.Threading.ThreadPool"] = null,
        ["System.Threading.Timer"] = null,
        ["System.Timers.Timer"] = null,
        ["System.Threading.Tasks.Task"] = [".ctor", "Run", "Start", "ContinueWith", "get_Factory"],
        ["System.Threading.Tasks.Task`1"] = [".ctor", "Start", "ContinueWith", "get_Factory"],
        ["System.Threading.Tasks.TaskFactory"] = null,
        ["System.Threading.Tasks.TaskFactory`1"] = null,
        ["System.Threading.Tasks.Parallel"] = null,
        ["System.Linq.ParallelEnumerable"] = null,
        ["System.Threading.SynchronizationContext"] = ["Post", "Send"]
    };

    private static readonly HashSet<string> Synchronisers = new(StringComparer.Ordinal)
    {
        "System.Threading.Monitor", "System.Threading.Interlocked", "System.Threading.Volatile",
        "System.Threading.Lock", "System.Threading.SpinLock", "System.Threading.Mutex",
        "System.Threading.Semaphore", "System.Threading.SemaphoreSlim", "System.Threading.ReaderWriterLock",
        "System.Threading.ReaderWriterLockSlim", "System.Threading.EventWaitHandle",
        "System.Threading.ManualResetEvent", "System.Threading.ManualResetEventSlim",
        "System.Threading.AutoResetEvent", "System.Threading.CountdownEvent", "System.Threading.Barrier",
        "System.Threading.ThreadLocal`1", "System.Threading.AsyncLocal`1"
    };

    private static readonly HashSet<string> CallerThreadCalls = new(StringComparer.Ordinal)
    {
        "System.Linq.Enumerable", "System.Linq.Queryable", "System.Array", "System.MemoryExtensions",
        "System.String", FrameworkTypes.DelegateName, FrameworkTypes.MulticastDelegateName, "System.Lazy`1",
        "System.Lazy`2",
        "System.Collections.Generic.List`1", "System.Collections.Generic.HashSet`1",
        "System.Collections.Generic.SortedSet`1", "System.Collections.Generic.Comparer`1",
        "System.Collections.Generic.EqualityComparer`1", "System.Collections.Generic.CollectionExtensions",
        "System.Text.RegularExpressions.Regex"
    };

    public static IReadOnlyList<string> Find(ModuleDefinition module)
    {
        List<string> reasons = [];
        HashSet<string> stated = new(StringComparer.Ordinal);

        void Add(string reason)
        {
            if (stated.Add(reason)) reasons.Add(reason);
        }

        if (module.ManagedEntryPointMethod is null)
            Add("the module has no entry point and a caller outside it may enter on any thread");

        foreach (var type in module.GetAllTypes())
        {
            foreach (var implemented in type.Interfaces)
                if (TypeName(implemented.Interface) == StateMachine)
                    Add($"{type.FullName} is an async method's state and a continuation may resume on another thread "
                        + "while another call runs");

            foreach (var field in type.Fields)
                if (FrameworkTypes.IsThreadStatic(field))
                    Add($"{field.FullName} is thread static and its declaring program expects a second thread");

            foreach (var method in type.Methods)
            {
                if (method is { IsVirtual: true, Name.Value: "Finalize", Parameters.Count: 0 })
                    Add($"{method.FullName} is a finalizer and runs on the finalizer thread");

                if (method.CilMethodBody is not { } body) continue;

                foreach (var instruction in body.Instructions)
                    if (instruction.Operand is IMethodDescriptor called
                        && OwnDefinitions.FindMethod(called) is null)
                        Read(method, called, Add);
            }
        }

        foreach (var reason in FrameworkReentryReasons(module)) Add(reason);

        foreach (var reason in CallbackReasons(module)) Add(reason);

        return reasons;
    }

    /// <summary>Returns a reason for each delegate the framework may call back from inside a host call.</summary>
    public static IEnumerable<string> CallbackReasons(ModuleDefinition module)
    {
        return PassedDelegates.Of(module).Select(passed =>
            $"the module passes the framework a {passed.FullName} of its own and the framework calls back into it from "
            + "inside an entry already running");
    }

    /// <summary>
    ///     Returns why the host may enter the engine to find the class of an object. The build adds that entry wherever
    ///     the module's objects reach the host.
    /// </summary>
    public static IEnumerable<string> HeldClassReasons(HostObjectTypes held)
    {
        if (held.FindClass is not null)
            yield return "the host finds the class of a module object it holds through an entry from inside the host "
                         + "call that reads the object";
    }

    public static IEnumerable<string> FrameworkReentryReasons(ModuleDefinition module)
    {
        if (HostObjectTypes.HasFrameworkCallbacks(module))
            yield return "the module makes objects of its own classes and the framework calls back into their members. "
                         + "An entry is entered again from inside one already running";

        if (HostObjectTypes.ReadsOwnBack(module))
            yield return "the framework returns objects of the module's own classes and their class is found through "
                         + "an entry from inside the host call returning them";
    }

    private static void Read(MethodDefinition caller, IMethodDescriptor called, Action<string> add)
    {
        var declaring = TypeName(called.DeclaringType);
        var member = called.Name?.Value ?? "";
        var where = $"{caller.FullName} calls {declaring}::{member}";

        if (StartingMembers.TryGetValue(declaring, out var starting) && (starting is null || starting.Contains(member)))
        {
            add($"{where}: it starts work on another thread");

            return;
        }

        // An event accessor the compiler writes for a field-like event swaps its delegate with
        // Interlocked whether or not a second thread ever runs.
        var synchronising = Synchronisers.Contains(declaring)
                            || declaring.StartsWith(Concurrent, StringComparison.Ordinal);
        if (synchronising && !IsEventAccessor(caller))
        {
            add($"{where}: this is only needed where a second thread runs");

            return;
        }

        if (CallerThreadCalls.Contains(declaring) || called.Signature is not { } signature) return;

        foreach (var parameter in signature.ParameterTypes)
            if (IsDelegate(parameter))
            {
                add($"{where} with a delegate it may call on another thread");

                return;
            }
    }

    private static bool IsEventAccessor(MethodDefinition method)
    {
        var name = method.Name?.Value ?? "";

        return method.IsSpecialName
               && (name.StartsWith("add_", StringComparison.Ordinal)
                   || name.StartsWith("remove_", StringComparison.Ordinal));
    }

    private static bool IsDelegate(TypeSignature parameter)
    {
        if (parameter.GetUnderlyingTypeDefOrRef() is not { } type) return false;

        type.Resolve((type as IModuleProvider)?.ContextModule?.RuntimeContext, out TypeDefinition? resolved);
        if (resolved is not null)
            return resolved.IsDelegate;

        var name = type.Name?.Value ?? "";

        return name.StartsWith("Func`", StringComparison.Ordinal)
               || name.StartsWith("Action", StringComparison.Ordinal)
               || name.StartsWith("Predicate`", StringComparison.Ordinal)
               || name.StartsWith("Comparison`", StringComparison.Ordinal)
               || name.EndsWith("Handler", StringComparison.Ordinal)
               || name.EndsWith("Callback", StringComparison.Ordinal);
    }

    private static string TypeName(ITypeDescriptor? type)
    {
        ITypeDescriptor? plain = type is TypeSpecification { Signature: { } signature }
            ? signature.GetUnderlyingTypeDefOrRef()
            : type;

        return plain?.FullName ?? "";
    }
}
