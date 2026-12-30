using System.Buffers.Binary;
using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Compile.Calls;
using CyutieVM.Core.Front.Cil.Patterns;
using CyutieVM.Core.Front.Metadata;
using CyutieVM.Core.Front.Reflection;
using CyutieVM.Core.Front.Rewriting;
using CyutieVM.Core.Front.Structs;

namespace CyutieVM.Core.Front.Cil;

/// <summary>
///     Simplifies casts and type tests of a delegate type where the value is known to be a delegate or null.
/// </summary>
internal sealed class DelegateCastRewrite : IInputRewrite
{
    public void Apply(RewriteContext context)
    {
        var module = context.Module;

        var constructors = DelegateChainSynthesis.ConstructorsOf(module);
        if (constructors.Count == 0) return;

        var numbers = DrawNumbers(constructors.Keys, context.Options.Keys);

        List<MethodDefinition> methods = [.. module.GetAllTypes().SelectMany(type => type.Methods)];
        var hosts = ConventionPlanner.ReceivesHostDelegates(methods);
        var numbered = false;

        foreach (var method in methods)
        {
            if (method.CilMethodBody is not { } body) continue;

            var code = body.Instructions;
            var stack = LiftedBody.Of(body).Stack;
            for (var at = 1; at < code.Count; at++)
            {
                if (code[at] is not { OpCode.Code: CilCode.Castclass or CilCode.Isinst, Operand: ITypeDefOrRef target }
                    || target.FullName is not { } tested
                    || !TestsDelegate(numbers, target, tested))
                    continue;

                // Every value that may reach the test counts. A cached lambda reaches it by two paths. A null passes
                // any cast.
                if (ProducedTypes(stack, body, code[at]) is not { } produced) continue;
                if (produced.Count == 0)
                {
                    Drop(stack, code[at]);

                    continue;
                }

                if (!produced.All(type => FrameworkTypes.IsDelegateBase(type) || numbers.ContainsKey(type.FullName)))
                    continue;

                if (FrameworkTypes.IsDelegateBase(target) || produced.All(type => type.FullName == tested))
                {
                    Drop(stack, code[at]);

                    continue;
                }

                if (!hosts && numbers.Count == 1 && numbers.ContainsKey(tested))
                {
                    Drop(stack, code[at]);

                    continue;
                }

                var number = numbers.GetValueOrDefault(tested);
                DelegateTypeNumbers.NoteTested(code[at], number, hosts);
                numbered |= number > 0;
            }
        }

        if (numbered) NumberCreations(methods, numbers);
    }

    // The declared types of the values that may reach a test other than null. Returns null when one is unknown.
    private static List<TypeSignature>? ProducedTypes(StackProducers stack, CilMethodBody body, CilInstruction test)
    {
        if (stack.Sources(test, 0) is not { } sources) return null;

        List<TypeSignature> types = [];
        foreach (var source in sources)
        {
            if (source.OpCode.Code == CilCode.Ldnull) continue;
            if (StackProducers.TypeOf(source, body) is not { FullName: not null } type) return null;

            types.Add(type);
        }

        return types;
    }

    // Type tests compare the type number stored in each delegate. The numbers are random per build to reveal nothing
    // about the names. Zero means a delegate the host made.
    private static Dictionary<string, int> DrawNumbers(IEnumerable<string> names, KeySchedule keys)
    {
        var draw = new Random(BinaryPrimitives.ReadInt32LittleEndian(keys.Subkey("delegate-types/v1", 4)));
        HashSet<int> taken = [];
        Dictionary<string, int> numbers = new(StringComparer.Ordinal);
        foreach (var name in names.Order(StringComparer.Ordinal))
        {
            var number = draw.Next(1, int.MaxValue);
            while (!taken.Add(number)) number = draw.Next(1, int.MaxValue);

            numbers[name] = number;
        }

        return numbers;
    }

    private static bool TestsDelegate(Dictionary<string, int> numbers, ITypeDefOrRef target, string name)
    {
        return FrameworkTypes.IsDelegateBase(target)
               || numbers.ContainsKey(name)
               || PassedDelegates.IsDelegate(target.ToTypeSignature(false));
    }

    private static void NumberCreations(List<MethodDefinition> methods, Dictionary<string, int> numbers)
    {
        foreach (var method in methods)
        {
            if (method.CilMethodBody is not { } body) continue;

            foreach (var instruction in body.Instructions)
                if (instruction is { OpCode.Code: CilCode.Newobj, Operand: IMethodDescriptor made }
                    && DelegateShape.IsDelegateConstructor(made)
                    && DelegateShape.ConstructedName(made) is { } name
                    && numbers.TryGetValue(name, out var number))
                    DelegateTypeNumbers.RecordNumber(instruction, number);
        }
    }

    private static void Drop(StackProducers stack, CilInstruction test)
    {
        test.OpCode = CilOpCodes.Nop;
        test.Operand = null;
        stack.Invalidate();
    }
}
