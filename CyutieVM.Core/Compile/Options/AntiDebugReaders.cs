namespace CyutieVM.Core;

/// <summary>Specifies which facts about its own process an anti-debug artifact reads.</summary>
[Flags]
public enum AntiDebugReaders
{
    /// <summary>No reader.</summary>
    None = 0,

    /// <summary>
    ///     Compares routines with pairs of the same IL for a jump or a breakpoint written over one of them.
    /// </summary>
    Hooks = 1,

    /// <summary>Reads whether a tracing session has the runtime's own events enabled.</summary>
    Tracer = 2,

    /// <summary>Reads the environment a profiler, a tracer or an edit and continue host is started through.</summary>
    Profiler = 4,

    /// <summary>Hashes bodies and data in the mapped image and compares them with what the build wrote.</summary>
    Integrity = 8,

    /// <summary>Reads whether a debugger is attached to the process.</summary>
    Debugger = 16,

    /// <summary>Reads whether the runtime's own compiler is what executes the module's code.</summary>
    Executor = 32,

    /// <summary>Compares where the runtime put the stack with where it put the collected heap.</summary>
    Layout = 64,

    /// <summary>Compares what the processor's instructions compute with a software version of the same work.</summary>
    Cpu = 128,

    /// <summary>Every reader.</summary>
    All = Hooks | Tracer | Profiler | Integrity | Debugger | Executor | Layout | Cpu,

    /// <summary>Every reader that a build compiled ahead of time can use.</summary>
    Native = Tracer | Profiler | Debugger | Layout | Cpu
}
