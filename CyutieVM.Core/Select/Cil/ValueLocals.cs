using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Front.Ssa;

namespace CyutieVM.Core.Select.Cil;

internal sealed class ValueLocals
{
    private readonly List<CilLocalVariable> _declared = [];
    private readonly Dictionary<SsaValue, CilLocalVariable> _homes = [];
    private readonly Dictionary<int, CilLocalVariable> _temps = [];
    private readonly ModuleDefinition _module;
    private readonly MethodDefinition? _own;
    private readonly TypeSignature _word;

    public ValueLocals(ModuleDefinition module, MethodDefinition? own = null)
    {
        _module = module;
        _own = own;
        _word = module.CorLibTypeFactory.UInt64;

        // Keeps the original locals at their indices because copied instructions refer to them.
        if (own?.CilMethodBody is { } body) _declared.AddRange(body.LocalVariables);
    }

    public IReadOnlyList<CilLocalVariable> Declared => _declared;

    public CilLocalVariable Of(SsaValue value, TypeSignature? held = null)
    {
        if (_homes.TryGetValue(value, out var home))
        {
            // A merge can be requested before its type is known and takes the type of a later request.
            if (held is not null && home.VariableType.ElementType is ElementType.I8 or ElementType.U8)
                home.VariableType = _module.DefaultImporter.ImportTypeSignature(held);

            return home;
        }

        home = Declare(Slot(value) ?? held ?? _word);
        _homes[value] = home;

        return home;
    }

    public CilLocalVariable Temp(int slot, TypeSignature? held = null)
    {
        if (!_temps.TryGetValue(slot, out var home))
        {
            home = Declare(held ?? _word);
            _temps[slot] = home;

            return home;
        }

        // A break is written before it is read and that write gives the type.
        if (held is not null && home.VariableType.ElementType is ElementType.I8 or ElementType.U8)
            home.VariableType = held;

        return home;
    }

    public void AdoptLocals(IReadOnlyList<CilLocalVariable> locals)
    {
        _declared.AddRange(locals);
    }

    public CilLocalVariable Fresh(TypeSignature? held = null)
    {
        return held is not null ? Declare(held) : Declare();
    }

    private CilLocalVariable Declare()
    {
        return Declare(_word);
    }

    private TypeSignature? Slot(SsaValue value)
    {
        if (_own is null) return null;

        if (value.Variable.IsParameter)
        {
            if (value.Variable.Index < 0)
                return _own.DeclaringType?.ToTypeSignature(_own.DeclaringType.IsValueType);

            return value.Variable.Index < _own.Parameters.Count
                ? _own.Parameters[value.Variable.Index].ParameterType
                : null;
        }

        var locals = _own.CilMethodBody?.LocalVariables;
        return locals is not null && value.Variable.Index >= 0 && value.Variable.Index < locals.Count
            ? locals[value.Variable.Index].VariableType
            : null;
    }

    private CilLocalVariable Declare(TypeSignature held)
    {
        var local = new CilLocalVariable(_module.DefaultImporter.ImportTypeSignature(held));
        _declared.Add(local);

        return local;
    }
}
