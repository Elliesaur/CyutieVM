using System.Diagnostics.Tracing;
using System.Reflection;
using System.Runtime;
using System.Runtime.CompilerServices;

namespace CyutieVM.Core.Vm;

/// <summary>
///     Gets the length of a method's compiled code from the runtime's compile event. Falls back to the runtime's own
///     count if the event does not come in time.
/// </summary>
public sealed class JittedSize : EventListener
{
    private const string Source = "Microsoft-Windows-DotNETRuntime";

    private const string Event = "MethodJittingStarted";

    private const string Supported = "System.Diagnostics.Tracing.EventSource.IsSupported";

    private const EventKeywords Compiling = (EventKeywords)0x10;

    private const int Patience = 10000;

    private static JittedSize? _held;

    private readonly ManualResetEventSlim _heard = new(false);
    private readonly int _token;
    private readonly string _name;
    private ulong _size;
    private bool _asked;

    private JittedSize(RuntimeMethodHandle method)
    {
        var found = MethodBase.GetMethodFromHandle(method)!;
        _token = found.MetadataToken;
        _name = found.Name;
    }

    /// <summary>
    ///     Returns the code length of the one method the program asks about. The method must not have been compiled
    ///     yet.
    /// </summary>
    public static ulong Of(RuntimeMethodHandle method)
    {
        var held = Volatile.Read(ref _held);
        if (held is null)
        {
            Interlocked.CompareExchange(ref _held, new JittedSize(method), null);
            held = _held!;
        }

        return held.Ask(method);
    }

    private void EnableRuntime()
    {
        foreach (var source in EventSource.GetSources())
            if (source.Name == Source) EnableEvents(source, EventLevel.Verbose, Compiling);
    }

    // Callers wait here because a method is compiled only once.
    private ulong Ask(RuntimeMethodHandle method)
    {
        lock (_heard)
        {
            if (_asked) return _size;

            // The runtime's count gives the same length if events are off or arrive too late.
            var raises = !AppContext.TryGetSwitch(Supported, out var on) || on;
            if (raises) EnableRuntime();

            var before = JitInfo.GetCompiledILBytes(currentThread: true);
            RuntimeHelpers.PrepareMethod(method);
            var counted = (ulong)(JitInfo.GetCompiledILBytes(currentThread: true) - before);
            if (!raises || !_heard.Wait(Patience)) _size = counted;

            _asked = true;
            Dispose();

            return _size;
        }
    }

    /// <summary>Takes the length from the event of the method asked about.</summary>
    protected override void OnEventWritten(EventWrittenEventArgs raised)
    {
        if (raised.EventName is not { } named || !named.StartsWith(Event, StringComparison.Ordinal)
            || raised.PayloadNames is not { } names || raised.Payload is not { } values)
            return;

        var token = 0;
        var size = 0U;
        string? method = null;
        for (var at = 0; at < names.Count; at++)
        {
            if (names[at] == "MethodToken") token = unchecked((int)(uint)values[at]!);
            else if (names[at] == "MethodILSize") size = (uint)values[at]!;
            else if (names[at] == "MethodName") method = (string?)values[at];
        }

        if (token != _token || method != _name) return;

        _size = size;
        _heard.Set();
    }
}
