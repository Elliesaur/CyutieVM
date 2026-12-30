using AsmResolver.DotNet;
using AsmResolver.DotNet.Collections;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;

namespace CyutieVM.Core.Generate.Emit;

/// <summary>Relations the engine maintains over its own locations for predicates to test.</summary>
internal sealed class EngineInvariants
{
    private readonly TypeSignature? _object;
    private readonly List<(EngineField Lower, EngineField Upper)> _orders = [];
    private IReadOnlySet<MethodDefinition> _early = new HashSet<MethodDefinition>();

    public EngineInvariants(TypeSignature? housed)
    {
        _object = housed;
    }

    public int Count => _orders.Count;

    /// <summary>Declares that one field never exceeds another as an unsigned number.</summary>
    public void AtMost(EngineField lower, EngineField upper)
    {
        _orders.Add((lower, upper));
    }

    /// <summary>Determines which bodies run while the engine is still sizing its locations.</summary>
    public void FindEarlyBodies(IReadOnlyList<TypeDefinition> declared)
    {
        _early = ConstructedBodies.Reaching(declared);
    }

    /// <summary>
    /// Returns whether a body can reach a relation and runs only after the engine has sized its locations.
    /// </summary>
    public bool Offers(MethodDefinition method)
    {
        if (Count == 0 || _early.Contains(method)) return false;

        var state = StateParameter.In(method, _object);

        return _orders.Any(held => Reaches(held.Lower, held.Upper, state));
    }

    /// <summary>
    /// Writes a test that leaves one value on the stack. Returns <c>null</c> if the body can reach no relation.
    /// </summary>
    public List<CilInstruction>? Test(MethodDefinition method, Random draw)
    {
        if (_early.Contains(method)) return null;

        var state = StateParameter.In(method, _object);
        var orders = _orders.Where(held => Reaches(held.Lower, held.Upper, state)).ToList();
        if (orders.Count == 0) return null;

        List<CilInstruction> test = [];
        var (lower, upper) = orders[draw.Next(orders.Count)];
        lower.Read(test, state);
        upper.Read(test, state);
        test.Add(new CilInstruction(CilOpCodes.Cgt_Un));
        test.Add(new CilInstruction(CilOpCodes.Ldc_I4_0));
        test.Add(new CilInstruction(CilOpCodes.Ceq));

        return test;
    }

    private static bool Reaches(EngineField field, Parameter? state)
    {
        return state is not null || !field.IsInObject;
    }

    private static bool Reaches(EngineField lower, EngineField upper, Parameter? state)
    {
        return Reaches(lower, state) && Reaches(upper, state);
    }
}
