using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using CyutieVM.Core.Generate.Emit.Analysis;

namespace CyutieVM.Core.Compile.Shaping.Engine;

/// <summary>The values one body offers to an expression written into it at a given position.</summary>
internal sealed class ValueSources
{
    private readonly CilMethodBody _body;
    private readonly List<(ValueSource Source, int Local)> _values = [];
    private readonly int _locals;
    private LocalAssignment? _assignment;

    public ValueSources(MethodDefinition method, CilMethodBody body)
    {
        _body = body;
        _locals = body.LocalVariables.Count;

        for (var at = 0; at < body.LocalVariables.Count; at++)
            if (ValueSource.Of(body.LocalVariables[at]) is { } local)
                _values.Add((local, at));

        foreach (var parameter in method.Parameters)
            if (ValueSource.Of(parameter) is { } argument)
                _values.Add((argument, -1));
    }

    public bool Any => _values.Count > 0;

    public bool Has(int at)
    {
        return Reaching(at) > 0;
    }

    /// <summary>
    ///     Determines whether a local that the body had when this was made is written on every path to a position.
    /// </summary>
    public bool Writes(int at, CilLocalVariable local)
    {
        var index = local.Index;
        if (index < 0 || index >= _locals || _body.LocalVariables[index] != local) return false;

        _assignment ??= new LocalAssignment(_body);

        return _assignment.IsAssigned(at, index);
    }

    /// <summary>Chooses one value to read at a position. The caller has checked that one exists.</summary>
    public ValueSource Pick(int at, Random draw)
    {
        _assignment ??= new LocalAssignment(_body);

        var wanted = draw.Next(Reaching(at));
        foreach (var (source, local) in _values)
            if ((local < 0 || _assignment.IsAssigned(at, local)) && wanted-- == 0)
                return source;

        throw new InvalidOperationException("A draw requested a value from a position that reads none.");
    }

    private int Reaching(int at)
    {
        _assignment ??= new LocalAssignment(_body);

        var reaching = 0;
        foreach (var (source, local) in _values)
            if (local < 0 || _assignment.IsAssigned(at, local))
                reaching++;

        return reaching;
    }
}
