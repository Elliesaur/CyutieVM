using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Metadata;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Compile.Shaping.Engine;

namespace CyutieVM.Core.Compile.ParserTricks.Members;

/// <summary>
///     Names the types of the engine like the one a compiler keeps its data in. A decompiler shows no code for such a
///     type and leaves it out of a project it writes.
/// </summary>
internal sealed class HiddenTypes : ImageTrick
{
    private const string Prefix = "<PrivateImplementationDetails>";

    public override string Name => "hidden-types";

    public override ParserTrickLayer Layer => ParserTrickLayer.Members;

    public override void Prepare(ModuleEditor module)
    {
        var generated = new MemberReference(
            new TypeReference(
                module.Module, module.Module.CorLibTypeFactory.CorLibScope, "System.Runtime.CompilerServices",
                "CompilerGeneratedAttribute"),
            ".ctor",
            MethodSignature.CreateInstance(module.Module.CorLibTypeFactory.Void));
        foreach (var type in module.Module.TopLevelTypes)
        {
            // The type that carries the watermark keeps its name because others look for it.
            if (type.Namespace?.ToString() != RuntimeRenamer.Marker || type.Name == RuntimeRenamer.Marker) continue;

            type.Name = Prefix + type.Name;
            type.CustomAttributes.Add(new CustomAttribute(generated, new CustomAttributeSignature()));
        }
    }

    public override void Apply(ImageEditor image)
    {
        var types = image.Rows<TypeDefinitionRow>();
        foreach (var name in image.EngineTypes.Select(type => types[(int)type - 1].Name))
            if (image.ReadString(name).StartsWith(Prefix, StringComparison.Ordinal))
                image.OfferBytes(facts => facts.Heap<StringsStream>(name, Prefix.Length));
    }
}
