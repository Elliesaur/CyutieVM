using CyutieVM.Core.Front.Cil;
using Echo.Code;
using Echo.Platforms.AsmResolver;

namespace CyutieVM.Core.Front.Ssa;

/// <summary>Maps Echo's CIL variable wrappers to <see cref="SsaVariable" />.</summary>
internal static class EchoVariableMapping
{
    public static SsaVariable ToSsaVariable(IVariable variable)
    {
        return variable switch
        {
            CilVariable local => new SsaVariable(false, local.Variable.Index),
            CilParameter parameter => new SsaVariable(true, parameter.Parameter.Index),
            _ => throw new UnsupportedIlException(null,
                $"Echo's CilArchitecture returned an unexpected variable kind {variable.GetType().Name} instead of "
                + "CilVariable/CilParameter.")
        };
    }
}
