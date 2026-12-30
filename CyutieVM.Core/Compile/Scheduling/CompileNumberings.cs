using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using CyutieVM.Core.Compile.Calls;
using CyutieVM.Core.Generate.Forms;

namespace CyutieVM.Core.Compile.Scheduling;

/// <summary>The numberings a pass assigns in the order its methods first request them.</summary>
internal sealed class CompileNumberings
{
    public CompileNumberings(ConstantPool constants, ExternalResolver externals, IdentityRegister? kinds)
    {
        Constants = constants;
        Externals = externals;
        Kinds = kinds;
    }

    public ConstantPool Constants { get; }

    public ExternalResolver Externals { get; }

    public IdentityRegister? Kinds { get; }

    public (int Literals, int Calls, int Types, int Kinds) Sizes =>
        (Constants.Literals.Count, Externals.Calling.Count, Externals.Typing.Count, Kinds?.Types.Count ?? 0);

    public bool Begins(CompileNumberings longer)
    {
        return Constants.Literals.Begins(longer.Constants.Literals)
               && Externals.Calling.Begins(longer.Externals.Calling)
               && Externals.Typing.Begins(longer.Externals.Typing)
               && (Kinds is null || (longer.Kinds is not null && Kinds.Types.Begins(longer.Kinds.Types)));
    }

    public CompileNumberings Reading()
    {
        return new CompileNumberings(
            ConstantPool.Over(Constants.Literals.Reading()),
            ExternalResolver.Over(Externals.Calling.Reading(), Externals.Typing.Reading()),
            Kinds is null ? null : IdentityRegister.Over(Kinds.Types.Reading()));
    }

    public CompileNumberings Copy()
    {
        return new CompileNumberings(
            ConstantPool.Over(Constants.Literals.Copy()),
            ExternalResolver.Over(Externals.Calling.Copy(), Externals.Typing.Copy()),
            Kinds is null ? null : IdentityRegister.Over(Kinds.Types.Copy()));
    }

    public void Forecast(MethodRequests asks)
    {
        foreach (var (key, value) in asks.Literals) Constants.Literals.NumberOf(key, value);
        foreach (var (key, value) in asks.Calls) Externals.Calling.NumberOf(key, value);
        foreach (var (key, value) in asks.Types) Externals.Typing.NumberOf(key, value);
        if (Kinds is null) return;

        foreach (var (key, value) in asks.Kinds) Kinds.Types.NumberOf(key, value);
    }

    public MethodRequests Requests()
    {
        return new MethodRequests
        {
            Literals = Constants.Literals.RequestedPairs(),
            Calls = Externals.Calling.RequestedPairs(),
            Types = Externals.Typing.RequestedPairs(),
            Kinds = Kinds?.Types.RequestedPairs() ?? []
        };
    }

    public string GetResults()
    {
        return string.Join(
            "\n",
            Constants.Literals.Replays(),
            Externals.Calling.Replays(),
            Externals.Typing.Replays(),
            Kinds?.Types.Replays() ?? "");
    }

    public bool TryTake(CompileNumberings reading)
    {
        var literals = Constants.Literals.Agreeing(reading.Constants.Literals, SameLiteral);
        var calls = Externals.Calling.Agreeing(reading.Externals.Calling, SameCall);
        var types = Externals.Typing.Agreeing(reading.Externals.Typing, SameType);
        var kinds = Kinds is null || reading.Kinds is null
            ? null
            : Kinds.Types.Agreeing(reading.Kinds.Types, static (a, b) => a == b);

        if (literals is null || calls is null || types is null) return false;
        if (Kinds is not null && kinds is null) return false;

        Constants.Literals.Append(literals);
        Externals.Calling.Append(calls);
        Externals.Typing.Append(types);
        if (kinds is not null) Kinds!.Types.Append(kinds);

        return true;
    }

    private static bool SameLiteral(PoolLiteral a, PoolLiteral b)
    {
        return a.Equals(b);
    }

    private static bool SameCall(ExternalCallInfo a, ExternalCallInfo b)
    {
        return ReferenceEquals(a, b)
               || (a.Reference == b.Reference && a.HostCall == b.HostCall
                                              && SignatureComparer.Default.Equals(
                                                  (IMethodDescriptor?)a.Descriptor, b.Descriptor));
    }

    private static bool SameType(ExternalTypeInfo a, ExternalTypeInfo b)
    {
        return a.Reference == b.Reference
               && SignatureComparer.Default.Equals((ITypeDescriptor?)a.Descriptor, b.Descriptor);
    }
}
