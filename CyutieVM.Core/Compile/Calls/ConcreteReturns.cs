using AsmResolver.DotNet;
using CyutieVM.Core.Compile.Layout;
using CyutieVM.Core.Front.Cil;

namespace CyutieVM.Core.Compile.Calls;

/// <summary>Finds the concrete type that every return of a body agrees on.</summary>
internal static class ConcreteReturns
{
    private const int MostRounds = 8;

    public static ConcreteReturnReadings Of(
        IReadOnlyList<MethodDefinition> bodies,
        IReadOnlyDictionary<TypeDefinition, TypeShape> objectShapes,
        CallBodies calls)
    {
        Dictionary<MethodDefinition, int> proven = new(ReferenceEqualityComparer.Instance);

        int? ResultOf(IMethodDescriptor callee, bool dispatches, int? receiver)
        {
            return ResultTypeOf(calls, proven, callee, dispatches, receiver);
        }

        Dictionary<FieldDefinition, int> fields = new(ReferenceEqualityComparer.Instance);

        Dictionary<MethodDefinition, StackOperands> operands = new(ReferenceEqualityComparer.Instance);

        int? FieldOf(FieldDefinition field)
        {
            return fields.TryGetValue(field, out var known) ? known : null;
        }

        for (var round = 0; round < MostRounds; round++)
        {
            var moved = false;
            List<TypeFlowStore> stores = [];

            foreach (var body in bodies)
            {
                if (!operands.TryGetValue(body, out var read) && body.CilMethodBody is { } code)
                    operands[body] = read = StackOperands.Of(code);

                var reading = TypeFlow.Of(body, objectShapes, ResultOf, FieldOf, read);
                stores.AddRange(reading.Stores);
                if (proven.ContainsKey(body)) continue;

                if (reading.Returns is not { } returns) continue;

                proven[body] = returns;
                moved = true;
            }

            var settled = AgreeingFields(stores);
            if (settled.Count != fields.Count)
            {
                fields = settled;
                moved = true;
            }

            if (!moved) break;
        }

        return new ConcreteReturnReadings { ProvenTypes = proven, Fields = fields };
    }

    public static int? ResultTypeOf(
        CallBodies calls,
        IReadOnlyDictionary<MethodDefinition, int> proven,
        IMethodDescriptor callee,
        bool dispatches,
        int? receiver)
    {
        return calls.BodyOf(callee, dispatches, receiver) is { } body && proven.TryGetValue(body, out var typeId)
            ? typeId
            : null;
    }

    private static Dictionary<FieldDefinition, int> AgreeingFields(IEnumerable<TypeFlowStore> stores)
    {
        Dictionary<FieldDefinition, int> agreed = new(ReferenceEqualityComparer.Instance);
        HashSet<FieldDefinition> left = new(ReferenceEqualityComparer.Instance);

        foreach (var store in stores)
        {
            if (left.Contains(store.Field)) continue;

            if (store.TypeId is not { } typeId
                || (agreed.TryGetValue(store.Field, out var seen) && seen != typeId))
            {
                left.Add(store.Field);
                agreed.Remove(store.Field);

                continue;
            }

            agreed[store.Field] = typeId;
        }

        return agreed;
    }
}
