using AsmResolver;
using AsmResolver.DotNet;
using AsmResolver.DotNet.Code;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Compile.Shaping.Engine;

namespace CyutieVM.Core.Compile.ParserTricks.Bodies;

/// <summary>
///     Adds methods nothing calls whose code ends inside an instruction. A search through all code stops at the first
///     one.
/// </summary>
internal sealed class ShortBodies : ImageTrick
{
    /// <summary>The low bits of a method header of one byte. The size of the code is in the bits above.</summary>
    private const int TinyHeader = 2;

    private const int SizeShift = 2;

    // Tools look for numbers, text, calls and fields. Each search only reads the operands it is after.
    private static readonly CilCode[] Ends =
    [
        CilCode.Ldc_I4, CilCode.Ldc_I8, CilCode.Ldc_R4, CilCode.Ldc_R8, CilCode.Ldstr, CilCode.Call, CilCode.Newobj,
        CilCode.Ldfld, CilCode.Stsfld
    ];

    public override string Name => "short-code";

    public override ParserTrickLayer Layer => ParserTrickLayer.Bodies;

    public override void Prepare(ModuleEditor module)
    {
        var like = module.FindOwners().First(type => type.Methods.Count > 0);
        var factory = module.Module.CorLibTypeFactory;
        var holder = new TypeDefinition(
            RuntimeRenamer.Marker, module.DrawName(like.Name!.ToString()),
            TypeAttributes.NotPublic | TypeAttributes.Abstract | TypeAttributes.Sealed, factory.Object.Type);
        var ends = Ends.ToArray();
        module.Random.Shuffle(ends);
        foreach (var end in ends)
        {
            byte[] code = [(byte)end, (byte)module.Random.Next(1, 0x80)];
            var method = new MethodDefinition(
                module.DrawName(like.Methods[0].Name!.ToString()), MethodAttributes.Assembly | MethodAttributes.Static,
                MethodSignature.CreateStatic(factory.Void))
            {
                MethodBody = new UnresolvedMethodBody(new SegmentReference(
                    new DataSegment([(byte)((code.Length << SizeShift) | TinyHeader), .. code])))
            };
            holder.Methods.Add(method);
            module.AddDecoy(method);
        }

        // A search reads the types in order.
        module.Module.TopLevelTypes.Insert(1, holder);
        module.Note([.. holder.Methods]);
    }

    public override void Apply(ImageEditor image)
    {
        foreach (var method in image.Noted) image.Offer(new MetadataToken(TableIndex.Method, method));
    }
}
