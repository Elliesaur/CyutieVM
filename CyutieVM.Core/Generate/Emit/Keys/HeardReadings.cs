using System.Buffers.Binary;
using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;

namespace CyutieVM.Core.Generate.Emit.Keys;

/// <summary>
///     Represents the readings an engine makes of what the runtime says as it compiles. All of them ask about one
///     method and the engine waits for only one event.
/// </summary>
internal sealed class HeardReadings
{
    private const string Purpose = "heard-site";

    private const int FewestLoads = 4;

    private const int MostLoads = 24;

    private readonly IlTarget _target;
    private readonly KeySchedule _keys;
    private readonly MethodDefinition _asks;
    private readonly List<HeardSite> _sites = [];
    private MethodDefinition? _measured;

    public HeardReadings(IlTarget target, KeySchedule keys, MethodDefinition asks)
    {
        _target = target;
        _keys = keys;
        _asks = asks;
    }

    public IReadOnlyList<HeardSite> Sites => _sites;

    private ModuleDefinition Module =>
        _target.Holder.DeclaringModule ?? throw new EmissionException("This engine's holder belongs to no module.");

    public HeardSite Add()
    {
        var drawn = _keys.Subkey($"{Purpose}/{_sites.Count}/v1", FactSite.DrawnBytes);
        _measured ??= Uncalled();

        var site = new HeardSite(
            _asks, _measured, ReadingFields.Record(_target), ReadingFields.Known(_target), drawn);
        _sites.Add(site);

        return site;
    }

    /// <summary>Writes the record of every site for the image the build wrote.</summary>
    public void Fill(Func<MethodDefinition, int> length, Func<FieldDefinition, byte[]> data)
    {
        foreach (var site in _sites)
            BinaryPrimitives.WriteUInt64LittleEndian(data(site.Record), site.Correct(length(_measured!)));
    }

    private MethodDefinition Uncalled()
    {
        var drawn = _keys.Subkey($"{Purpose}-method/v1", 1)[0];
        var body = new CilMethodBody();
        for (var left = FewestLoads + drawn % (MostLoads - FewestLoads); left > 0; left--)
        {
            body.Instructions.Add(new CilInstruction(CilOpCodes.Ldc_I4, left));
            body.Instructions.Add(CilOpCodes.Pop);
        }

        body.Instructions.Add(CilOpCodes.Ret);
        var method = new MethodDefinition(
            _target.NextName(), EngineAccess.Member, MethodSignature.CreateStatic(Module.CorLibTypeFactory.Void))
        {
            CilMethodBody = body
        };
        _target.Holder.Methods.Add(method);

        return method;
    }
}
