using AsmResolver.DotNet;
using AsmResolver.PE.DotNet.Metadata.Tables;

namespace CyutieVM.Core.Compile.ParserTricks.Members;

/// <summary>Gives every parameter of an engine routine the same name to hide which one printed code reads.</summary>
internal sealed class OneName : ImageTrick
{
    private const int Most = 4000;

    public override string Name => "one-name";

    public override ParserTrickLayer Layer => ParserTrickLayer.Members;

    public override void Prepare(ModuleEditor module)
    {
        var found = module.FindOwners().SelectMany(type => type.Methods)
            .Where(method => method.Parameters.Count > 1 && method.ParameterDefinitions.Count == 0)
            .ToArray();
        module.Random.Shuffle(found);
        foreach (var method in found.Take(Most))
        {
            var name = module.DrawName(method.DeclaringType!.Name!.ToString());
            for (var at = 1; at <= method.Parameters.Count; at++)
                method.ParameterDefinitions.Add(new ParameterDefinition((ushort)at, name, 0));
        }
    }

    public override void Apply(ImageEditor image)
    {
        var count = image.Rows<ParameterDefinitionRow>().Count;
        if (count == 0) return;

        // The rows no longer move because every trick adds its own behind them.
        foreach (var row in (uint[])[1, (uint)count / 2 + 1, (uint)count])
            image.OfferBytes(facts => facts.Row(new MetadataToken(TableIndex.Param, row)));
    }
}
