namespace CyutieVM.Core.Compile.Scheduling;

/// <summary>
///     What each method's latest compile requested from a build's numberings. It forecasts the next compile.
/// </summary>
internal sealed class CompileForecast
{
    private readonly Dictionary<string, MethodRequests> _requests = new(StringComparer.Ordinal);

    public MethodRequests Of(string method)
    {
        return _requests.TryGetValue(method, out var asks) ? asks : MethodRequests.None;
    }

    public void Record(string method, MethodRequests asks)
    {
        _requests[method] = asks;
    }
}
