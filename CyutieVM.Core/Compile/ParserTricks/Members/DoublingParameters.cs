using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;

namespace CyutieVM.Core.Compile.ParserTricks.Members;

/// <summary>
///     Adds an unused method to the types of the engine. Its parameter has a modifier whose types each name the next
///     one twice.
/// </summary>
internal sealed class DoublingParameters : ImageTrick
{
    private const int Parameters = 30000;

    public override string Name => "doubling-parameters";

    public override ParserTrickLayer Layer => ParserTrickLayer.Members;

    public override void Prepare(ModuleEditor module)
    {
        List<MethodDefinition> added = [];
        foreach (var type in module.FindOwners().Where(type => type.Methods.Count > 0))
        {
            var method = new MethodDefinition(
                module.DrawName(type.Methods[0].Name!.ToString()), MethodAttributes.Assembly | MethodAttributes.Static,
                MethodSignature.CreateStatic(module.Module.CorLibTypeFactory.Void))
            {
                CilMethodBody = new CilMethodBody { Instructions = { CilOpCodes.Ret } }
            };
            type.Methods.Add(method);
            module.AddDecoy(method);
            added.Add(method);
        }

        module.Note(added);
    }

    public override void Apply(ImageEditor image)
    {
        // The parameter is a pointer to a function. Every parameter of that function has the modifier.
        byte[] parameter = [(byte)ElementType.CModReqD, .. DoublingTypes.AddTypes(image), (byte)ElementType.I4];
        var signature = image.AddBlob(
        [
            0, 1, (byte)ElementType.Void,
            (byte)ElementType.FnPtr, 0, .. ImageEditor.Compress(Parameters), (byte)ElementType.Void,
            .. Enumerable.Repeat(parameter, Parameters).SelectMany(bytes => bytes)
        ]);
        var methods = image.Rows<MethodDefinitionRow>();
        foreach (var method in image.Noted) methods.GetRowRef(method).Signature = signature;
    }
}
