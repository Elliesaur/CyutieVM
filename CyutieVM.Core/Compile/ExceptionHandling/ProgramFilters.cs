using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;

namespace CyutieVM.Core.Compile.ExceptionHandling;

internal static class ProgramFilters
{
    public static bool AreDeclaredBy(IEnumerable<MethodDefinition> methods)
    {
        return methods.Any(method =>
            method.CilMethodBody is { } body
            && body.ExceptionHandlers.Any(handler =>
                handler.HandlerType == CilExceptionHandlerType.Filter));
    }
}
