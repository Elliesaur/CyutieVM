using AsmResolver.DotNet;
using CyutieVM.Core.Front.Metadata;

namespace CyutieVM.Core.Front.Cil;

/// <summary>The framework calls this compiler may remove when nothing uses their result.</summary>
internal static class PureFrameworkCalls
{
    public static bool Contains(IMethodDescriptor? callee)
    {
        return callee?.Name == "ToString"
               && callee.Signature is { ParameterTypes.Count: 0, HasThis: true }
               && CorLibScalars.Of(callee.DeclaringType) is not null;
    }
}
