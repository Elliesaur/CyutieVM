using AsmResolver.DotNet;

namespace CyutieVM.Core.Generate.Emit.Host;

/// <summary>Lists the calls during which a program rests. It waits there or shows what it worked out.</summary>
internal static class RestingCalls
{
    // An empty type or name prefix matches all of them.
    private static readonly (string Space, string Type, string Name)[] Known =
    [
        ("System", "Console", ""),
        ("System", "Environment", "Exit"),
        ("System.Diagnostics", "Process", "WaitForExit"),
        ("System.IO", "", "Flush"),
        ("System.IO", "", "Read"),
        ("System.IO", "", "Write"),
        ("System.Net.Sockets", "", ""),
        ("System.Runtime.CompilerServices", "TaskAwaiter", "GetResult"),
        ("System.Runtime.CompilerServices", "TaskAwaiter`1", "GetResult"),
        ("System.Threading", "Monitor", "Wait"),
        ("System.Threading", "SemaphoreSlim", "Wait"),
        ("System.Threading", "Thread", "Join"),
        ("System.Threading", "Thread", "Sleep"),
        ("System.Threading", "WaitHandle", "Wait"),
        ("System.Threading.Tasks", "Task", "Wait")
    ];

    public static bool Contains(IMethodDescriptor member)
    {
        if (member.DeclaringType is not { } type) return false;

        var space = type.Namespace?.ToString();
        var name = type.Name?.ToString();

        return Known.Any(
            call => call.Space == space && (call.Type.Length == 0 || call.Type == name)
                    && member.Name?.ToString().StartsWith(call.Name, StringComparison.Ordinal) == true);
    }
}
