using System.Buffers.Binary;
using System.Runtime;
using System.Runtime.CompilerServices;
using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;

namespace CyutieVM.Core.Generate.Emit.Keys;

/// <summary>Represents the readings an engine makes of what the runtime compiles.</summary>
internal sealed class CompiledReadings
{
    private const string Purpose = "compiled-site";

    private const int FewestLoads = 4;

    private const int MostLoads = 24;

    private readonly IlTarget _target;
    private readonly KeySchedule _keys;
    private readonly List<CompiledSite> _sites = [];

    public CompiledReadings(IlTarget target, KeySchedule keys)
    {
        _target = target;
        _keys = keys;
    }

    public IReadOnlyList<CompiledSite> Sites => _sites;

    private ModuleDefinition Module =>
        _target.Holder.DeclaringModule ?? throw new EmissionException("This engine's holder belongs to no module.");

    public CompiledSite Add()
    {
        var drawn = _keys.Subkey($"{Purpose}/{_sites.Count}/v1", FactSite.DrawnBytes + sizeof(int));
        var draw = new Random(BinaryPrimitives.ReadInt32LittleEndian(drawn.AsSpan(FactSite.DrawnBytes)));
        var corlib = Module.CorLibTypeFactory;

        var owner = new TypeDefinition(
            null,
            _target.NextName(),
            TypeAttributes.NestedAssembly | TypeAttributes.Sealed | TypeAttributes.Abstract,
            corlib.Object.ToTypeDefOrRef());
        _target.Holder.NestedTypes.Add(owner);
        var size = new FieldDefinition(_target.NextName(), EngineAccess.Field, corlib.Int64);
        owner.Fields.Add(size);

        // A method is compiled only once. Each site has its own measured method and another that takes the same path
        // ahead of it.
        var first = Uncalled(owner, draw);
        var measured = Uncalled(owner, draw);
        Measure(owner, first, measured, size);

        var site = new CompiledSite(
            measured, size, ReadingFields.Record(_target), ReadingFields.Known(_target), drawn);
        _sites.Add(site);

        return site;
    }

    /// <summary>Writes the record of every site for the image the build wrote.</summary>
    public void Fill(Func<MethodDefinition, int> length, Func<FieldDefinition, byte[]> data)
    {
        foreach (var site in _sites)
            BinaryPrimitives.WriteUInt64LittleEndian(data(site.Record), site.Correct(length(site.Measured)));
    }

    // The length is random to give each site its own answer.
    private MethodDefinition Uncalled(TypeDefinition owner, Random draw)
    {
        var body = new CilMethodBody();
        for (var left = draw.Next(FewestLoads, MostLoads); left > 0; left--)
        {
            body.Instructions.Add(new CilInstruction(CilOpCodes.Ldc_I4, draw.Next(sbyte.MaxValue)));
            body.Instructions.Add(CilOpCodes.Pop);
        }

        body.Instructions.Add(CilOpCodes.Ret);
        var method = new MethodDefinition(
            _target.NextName(), EngineAccess.Member, MethodSignature.CreateStatic(Module.CorLibTypeFactory.Void))
        {
            CilMethodBody = body
        };
        owner.Methods.Add(method);

        return method;
    }

    // A type initializer runs once however many threads ask. Nothing else can compile the method first.
    private void Measure(TypeDefinition owner, MethodDefinition first, MethodDefinition measured, FieldDefinition size)
    {
        var importer = Module.DefaultImporter;
        var prepares = importer.ImportMethod(typeof(RuntimeHelpers).GetMethod(
            nameof(RuntimeHelpers.PrepareMethod), [typeof(RuntimeMethodHandle)])!);
        var counts = importer.ImportMethod(
            typeof(JitInfo).GetMethod(nameof(JitInfo.GetCompiledILBytes), [typeof(bool)])!);
        var before = new CilLocalVariable(Module.CorLibTypeFactory.Int64);
        var body = new CilMethodBody { InitializeLocals = true };
        body.LocalVariables.Add(before);

        var il = body.Instructions;
        il.Add(CilOpCodes.Ldtoken, first);
        il.Add(CilOpCodes.Call, prepares);
        il.Add(CilOpCodes.Ldc_I4_1);
        il.Add(CilOpCodes.Call, counts);
        il.Add(CilOpCodes.Stloc, before);
        il.Add(CilOpCodes.Ldtoken, measured);
        il.Add(CilOpCodes.Call, prepares);
        il.Add(CilOpCodes.Ldc_I4_1);
        il.Add(CilOpCodes.Call, counts);
        il.Add(CilOpCodes.Ldloc, before);
        il.Add(CilOpCodes.Sub);
        il.Add(CilOpCodes.Stsfld, size);
        il.Add(CilOpCodes.Ret);

        owner.Methods.Add(new MethodDefinition(
            ".cctor",
            MethodAttributes.Private | MethodAttributes.Static | MethodAttributes.HideBySig
            | MethodAttributes.SpecialName | MethodAttributes.RuntimeSpecialName,
            MethodSignature.CreateStatic(Module.CorLibTypeFactory.Void))
        {
            CilMethodBody = body
        });
    }
}
