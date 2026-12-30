using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Metadata.Tables;

namespace CyutieVM.Core.Compile.ParserTricks.Members;

/// <summary>
///     Makes each method of the program an event accessor that a decompiler leaves out. In a static type each event has
///     two add rows. Decompilers read either the first with an abstract method or the last with none.
/// </summary>
internal sealed class HiddenMethods : ImageTrick
{
    private const MethodAttributes Shared = MethodAttributes.Private | MethodAttributes.Virtual
                                            | MethodAttributes.NewSlot | MethodAttributes.Abstract
                                            | MethodAttributes.HideBySig;

    public override string Name => "hidden-methods";

    public override ParserTrickLayer Layer => ParserTrickLayer.Members;

    public override void Prepare(ModuleEditor module)
    {
        List<MethodDefinition> shared = [];
        foreach (var type in module.FindOwners().Where(type => type is { IsAbstract: true, IsSealed: true }))
        {
            if (type.Methods.Count == 0) continue;

            var adds = new MethodDefinition(
                module.DrawName(type.Methods[^1].Name!.ToString()), Shared,
                MethodSignature.CreateInstance(module.Module.CorLibTypeFactory.Void));
            type.Methods.Add(adds);
            module.AddDecoy(adds);
            shared.Add(adds);
        }

        module.Note(shared);
    }

    public override void Apply(ImageEditor image)
    {
        var types = image.Rows<TypeDefinitionRow>().Count;
        var methods = image.Rows<MethodDefinitionRow>();
        var events = image.Rows<EventDefinitionRow>();
        var accessors = image.Rows<MethodSemanticsRow>().Select(row => row.Method).ToHashSet();
        var owners = image.Rows<EventMapRow>().Select(row => row.Parent).ToHashSet();
        var handler = image.Encode(CodedIndex.TypeDefOrRef, TableIndex.TypeRef, image.AddCoreType("System", "Action"));

        for (var type = 2U; type <= types; type++)
        {
            if (owners.Contains(type)) continue;

            var first = (uint)events.Count + 1;
            var (start, end) = image.MethodsOf(type);
            var adds = image.Noted.Where(method => method >= start && method < end).ToList();
            for (var method = start; method < end; method++)
            {
                if (accessors.Contains(method) || image.Decoys.Contains(method)) continue;

                var added = image.Encode(
                    CodedIndex.HasSemantics, TableIndex.Event,
                    image.Add(new EventDefinitionRow(0, methods[(int)method - 1].Name, handler)));
                Give(image, added, MethodSemanticsAttributes.RemoveOn, method);
                foreach (var shared in adds)
                {
                    Give(image, added, MethodSemanticsAttributes.AddOn, shared);
                    Give(image, added, MethodSemanticsAttributes.AddOn, 0);
                }
            }

            if (events.Count >= first) image.Add(new EventMapRow(type, first));
        }
    }

    private static void Give(ImageEditor image, uint added, MethodSemanticsAttributes role, uint method)
    {
        image.Insert(new MethodSemanticsRow(role, method, added), row => row.Association);
    }
}
