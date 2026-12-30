using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Compile.Calls;
using CyutieVM.Core.Front.Cil.Extensions;
using CyutieVM.Core.Front.Metadata;
using CyutieVM.Core.Front.Reflection;
using CyutieVM.Core.Front.Rewriting;
using CyutieVM.Core.Generate.Forms;
using Echo.DataFlow;

namespace CyutieVM.Core.Front.Cil;

/// <summary>
///     Passes the host a stand-in for each delegate the program makes and stores in a place declared as an object.
/// </summary>
internal sealed class HostDelegatesRewrite : IInputRewrite
{
    public static bool IsHostDelegateEntry(IMethodDescriptor? method)
    {
        return method is MethodDefinition { DeclaringType: { Namespace: null } owner } entry
               && owner.Name == HostObjectsRewrite.OwnerName
               && entry.Name?.ToString() is { } name
               && name.StartsWith(HostObjectsRewrite.HostDelegateName, StringComparison.Ordinal);
    }

    public static bool HasSites(ModuleDefinition module)
    {
        return Find(module).Count > 0;
    }

    /// <summary>Determines whether the build's engine gives objects holders on the host.</summary>
    public bool IsEnabled(RewriteContext context)
    {
        return TargetEngine.HasObjectHolders(context.Options);
    }

    public void Apply(RewriteContext context)
    {
        var module = context.Module;

        var sites = Find(module);
        if (sites.Count == 0) return;

        if (DelegateComparisons.FirstIn(module, KeepsIdentity(sites)) is { } shape)
            throw new NotSupportedException(
                $"The program stores a delegate of its own as an object and also compares or hashes one ({shape}). The "
                + "host gets one object for each delegate and two equal delegates over one method and target would "
                + "compare unequal.");

        Dictionary<string, MethodDefinition> entries = new(StringComparer.Ordinal);
        MethodDefinition EntryOf(TypeSignature delegateType)
        {
            var name = delegateType.FullName ?? throw new InvalidOperationException("A delegate type has no name.");
            if (!entries.TryGetValue(name, out var entry))
            {
                entry = HostObjectsRewrite.AddHostDelegateEntry(module, delegateType, entries.Count);
                entries[name] = entry;
            }

            return entry;
        }

        // Insert the calls that follow an instruction first because inserting before one moves it.
        foreach (var site in sites.Where(one => !one.Before))
            site.Body.Instructions.Insert(
                site.Body.Instructions.IndexOf(site.At) + 1, new CilInstruction(CilOpCodes.Call, EntryOf(site.Delegate)));

        // The instruction becomes the call to keep branches and handlers on it valid. A copy of the original follows.
        foreach (var site in sites.Where(one => one.Before))
        {
            var original = new CilInstruction(site.At.OpCode, site.At.Operand);
            site.At.OpCode = CilOpCodes.Call;
            site.At.Operand = EntryOf(site.Delegate);
            site.Body.Instructions.Insert(site.Body.Instructions.IndexOf(site.At) + 1, original);
        }

        foreach (var body in sites.Select(one => one.Body).Distinct()) body.SizeBranches();
    }

    // The host gets one object per delegate and delegate type.
    private static bool KeepsIdentity(IEnumerable<HostDelegateSite> sites)
    {
        List<GenericInstanceTypeSignature> types =
        [
            .. sites.Select(site => site.Delegate).Distinct(SignatureComparer.Default)
                .OfType<GenericInstanceTypeSignature>()
        ];

        return !types.Any(from => types.Any(to => !ReferenceEquals(from, to) && Variance.MayStandFor(from, to)));
    }

    private static List<HostDelegateSite> Find(ModuleDefinition module)
    {
        List<HostDelegateSite> sites = [];
        var constructed = PassedDelegates.ConstructedNames(module);
        if (constructed.Count == 0) return sites;

        foreach (var type in module.GetAllTypes())
        foreach (var method in type.Methods)
            if (method.CilMethodBody is { } body && !IsHostDelegateEntry(method))
                FindIn(body, constructed, sites);

        return sites;
    }

    private static void FindIn(CilMethodBody body, IReadOnlySet<string> constructed, List<HostDelegateSite> sites)
    {
        Dictionary<DataFlowNode<CilInstruction>, List<TypeSignature?>> producers = [];
        List<(DataFlowNode<CilInstruction> Consumer, int Depth, IReadOnlyList<ProducerInfo> Found)> slots = [];
        HashSet<(DataFlowNode<CilInstruction>, int)> places = [];

        var scan = new ObjectSlots(
            body,
            true,
            (consumer, depth, found) =>
            {
                places.Add((consumer, depth));
                slots.Add((consumer, depth, found));
                foreach (var one in found)
                {
                    if (!producers.TryGetValue(one.Node, out var types)) producers[one.Node] = types = [];

                    types.Add(one.Type);
                }
            });
        if (!scan.Run() || scan.Graph is not { } graph || producers.Count == 0) return;

        // A value whose every use is a location declared as an object is passed to the host where it is created.
        var uses = UsesOf(graph);
        HashSet<DataFlowNode<CilInstruction>> passedAtCreation = [];
        foreach (var (node, types) in producers)
        {
            if (node.Instruction is not { } instruction) continue;
            if (GetCommonDelegate(types, constructed) is not { } delegateType) continue;
            if (!OnlyReachesPlaces(node, uses, places)) continue;

            sites.Add(new HostDelegateSite(body, instruction, false, delegateType));
            passedAtCreation.Add(node);
        }

        // Any other stack-top value that is always that delegate type is passed to the host where it is read.
        HashSet<CilInstruction> passedAtRead = [];
        foreach (var (consumer, depth, found) in slots)
        {
            if (depth != 0 || consumer.Instruction is not { } reader || found.Count == 0) continue;
            if (GetCommonDelegate([.. found.Select(one => one.Type)], constructed) is not { } delegateType) continue;
            if (found.All(one => passedAtCreation.Contains(one.Node)) || !passedAtRead.Add(reader)) continue;

            sites.Add(new HostDelegateSite(body, reader, true, delegateType));
        }
    }

    private static TypeSignature? GetCommonDelegate(List<TypeSignature?> types, IReadOnlySet<string> constructed)
    {
        if (types.Count == 0 || types[0] is not { } declared) return null;
        if (types.Any(one => !SignatureComparer.Default.Equals(one, declared))) return null;

        return PassedDelegates.CanBePassed(declared, constructed) ? declared : null;
    }

    private static Dictionary<DataFlowNode<CilInstruction>, List<(DataFlowNode<CilInstruction>, int)>> UsesOf(
        DataFlowGraph<CilInstruction> graph)
    {
        Dictionary<DataFlowNode<CilInstruction>, List<(DataFlowNode<CilInstruction>, int)>> uses = [];
        foreach (var consumer in graph.Nodes)
        {
            if (consumer.IsExternal) continue;

            for (var index = 0; index < consumer.StackDependencies.Count; index++)
            foreach (var source in consumer.StackDependencies[index])
            {
                if (!uses.TryGetValue(source.Node, out var list)) uses[source.Node] = list = [];

                list.Add((consumer, consumer.StackDependencies.Count - 1 - index));
            }
        }

        return uses;
    }

    private static bool OnlyReachesPlaces(
        DataFlowNode<CilInstruction> producer,
        Dictionary<DataFlowNode<CilInstruction>, List<(DataFlowNode<CilInstruction>, int)>> uses,
        HashSet<(DataFlowNode<CilInstruction>, int)> places)
    {
        HashSet<DataFlowNode<CilInstruction>> seen = [];
        Stack<DataFlowNode<CilInstruction>> pending = new([producer]);
        while (pending.Count > 0)
        {
            var node = pending.Pop();
            if (!seen.Add(node)) continue;
            if (!uses.TryGetValue(node, out var reads)) return false;

            foreach (var (consumer, depth) in reads)
            {
                if (consumer.Instruction?.OpCode.Code == CilCode.Dup) pending.Push(consumer);
                else if (!places.Contains((consumer, depth))) return false;
            }
        }

        return true;
    }

    private readonly record struct HostDelegateSite(CilMethodBody Body, CilInstruction At, bool Before, TypeSignature Delegate);
}
