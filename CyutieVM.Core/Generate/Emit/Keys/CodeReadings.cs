using System.Buffers.Binary;
using AsmResolver.DotNet;
using AsmResolver.PE.DotNet.Cil;

namespace CyutieVM.Core.Generate.Emit.Keys;

/// <summary>Represents the readings an engine makes of its own running code.</summary>
internal sealed class CodeReadings
{
    private const string Purpose = "code-site";

    private readonly IlTarget _target;
    private readonly KeySchedule _keys;
    private readonly List<CodeSite> _sites = [];

    public CodeReadings(IlTarget target, KeySchedule keys)
    {
        _target = target;
        _keys = keys;
    }

    public IReadOnlyList<CodeSite> Sites => _sites;

    public CodeSite Add(IReadOnlyList<MethodDefinition> methods)
    {
        var record = ReadingFields.Record(_target);
        var known = ReadingFields.Known(_target);
        var site = new CodeSite(
            methods, record, known, _keys.Subkey($"{Purpose}/{_sites.Count}/v1", CodeSite.DrawnBytes));
        _sites.Add(site);

        return site;
    }

    /// <summary>
    ///     Writes the type each method ended up in beside every handle of it. A pass may have moved the method or
    ///     written the reading twice.
    /// </summary>
    public static void Settle(ModuleDefinition module)
    {
        foreach (var body in module.GetAllTypes().SelectMany(type => type.Methods)
                     .Select(method => method.CilMethodBody))
        {
            if (body is null) continue;

            for (var at = 1; at < body.Instructions.Count; at++)
                if (body.Instructions[at] is { OpCode.Code: CilCode.Ldtoken, Operand: TypeDefinition } owner
                    && body.Instructions[at - 1] is { OpCode.Code: CilCode.Ldtoken, Operand: MethodDefinition method })
                    owner.Operand = method.DeclaringType;
        }
    }

    /// <summary>Writes the record of every site for the image the build wrote.</summary>
    public void Fill(Func<MethodDefinition, byte[]> code, Func<FieldDefinition, byte[]> data)
    {
        Dictionary<MethodDefinition, byte[]> read = new(ReferenceEqualityComparer.Instance);
        foreach (var site in _sites)
            BinaryPrimitives.WriteUInt64LittleEndian(
                data(site.Record),
                site.Correct(method => read.TryGetValue(method, out var held) ? held : read[method] = code(method)));
    }
}
