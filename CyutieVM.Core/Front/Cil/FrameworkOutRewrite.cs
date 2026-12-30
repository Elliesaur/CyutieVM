using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Cil.Extensions;
using CyutieVM.Core.Front.Cil.Patterns;
using CyutieVM.Core.Front.Collections;
using CyutieVM.Core.Front.Generics;
using CyutieVM.Core.Front.Rewriting;
using CyutieVM.Core.Front.Text;
using Echo.Ast;
using Echo.Ast.Patterns;

namespace CyutieVM.Core.Front.Cil;

/// <summary>Calls the program's own routine in place of a framework member with an out parameter.</summary>
internal sealed class FrameworkOutRewrite : IInputRewrite
{
    private const string HostName = "OutRoutines";

    private const string PairName = "System.Collections.Generic.KeyValuePair`2";

    private static readonly CaptureGroup<CilInstruction> PairAddress = new("pair");

    // `pair.Deconstruct(out key, out value)` on the address of a local or an argument.
    private static readonly Pattern<Expression<CilInstruction>> PairOnAddress = ExpressionPattern
        .Instruction(new CilInstructionPattern(
            operand => operand is IMethodDescriptor { Name.Value: "Deconstruct", DeclaringType: { } pair }
                       && pair.ToTypeDefOrRef() is TypeSpecification { Signature: GenericInstanceTypeSignature generic }
                       && generic.GenericType.FullName == PairName,
            CilCode.Call, CilCode.Callvirt))
        .WithArguments(
            ExpressionPattern
                .Instruction(new CilInstructionPattern(
                    null, CilCode.Ldloca, CilCode.Ldloca_S, CilCode.Ldarga, CilCode.Ldarga_S))
                .CaptureInstruction(PairAddress),
            ExpressionPattern.Any<CilInstruction>(),
            ExpressionPattern.Any<CilInstruction>());

    // Maps each member to its replacement routine and the number of trailing out parameters.
    private static readonly Dictionary<(string Type, string Member), (string Name, int Outs)> Routines = new()
    {
        [("System.Collections.Generic.Stack`1", "TryPop")] = (nameof(OutRoutines.StackTryPop), 1),
        [("System.Collections.Generic.Stack`1", "TryPeek")] = (nameof(OutRoutines.StackTryPeek), 1),
        [("System.Collections.Generic.Queue`1", "TryDequeue")] = (nameof(OutRoutines.QueueTryDequeue), 1),
        [("System.Collections.Generic.Queue`1", "TryPeek")] = (nameof(OutRoutines.QueueTryPeek), 1),
        [("System.Collections.Generic.PriorityQueue`2", "TryDequeue")] =
            (nameof(OutRoutines.PriorityQueueTryDequeue), 2),
        [("System.Collections.Generic.PriorityQueue`2", "TryPeek")] = (nameof(OutRoutines.PriorityQueueTryPeek), 2),
        [(PairName, "Deconstruct")] = (nameof(OutRoutines.PairDeconstruct), 2),
        [("System.Collections.Generic.Dictionary`2", "TryGetValue")] = (nameof(OutRoutines.DictionaryTryGetValue), 1),
        [("System.Collections.Generic.IDictionary`2", "TryGetValue")] =
            (nameof(OutRoutines.AnyDictionaryTryGetValue), 1),
        [("System.Collections.Generic.SortedDictionary`2", "TryGetValue")] =
            (nameof(OutRoutines.AnyDictionaryTryGetValue), 1),
        [("System.Collections.Generic.SortedList`2", "TryGetValue")] =
            (nameof(OutRoutines.AnyDictionaryTryGetValue), 1),
        [("System.Collections.Generic.IReadOnlyDictionary`2", "TryGetValue")] =
            (nameof(OutRoutines.ReadOnlyDictionaryTryGetValue), 1)
    };

    public void Apply(RewriteContext context)
    {
        var module = context.Module;
        List<Site> sites = [];
        foreach (var method in module.GetAllTypes().SelectMany(type => type.Methods))
            if (method.CilMethodBody is { } body && body.Instructions.Any(one => CalledRoutine(one) is not null))
                sites.AddRange(SitesOf(body));

        sites.RemoveAll(ReadPairInPlace);
        if (sites.Count == 0) return;

        var host = RoutineCloner.Add(module, HostName, typeof(OutRoutines),
            sites.Select(site => site.Routine.Name).ToHashSet(StringComparer.Ordinal));
        foreach (var site in sites)
        {
            var routine = RoutineCloner.FindMethod(host, site.Routine.Name);
            site.Call.Become(CilOpCodes.Call, routine.MakeGenericInstanceMethod([.. site.Routine.Arguments]));
            site.Receiver?.BecomeValueLoad();
        }

        foreach (var body in sites.Select(site => site.Body).Distinct()) body.Instructions.CalculateOffsets();
    }

    private static IEnumerable<Site> SitesOf(CilMethodBody body)
    {
        var pairs = body.Instructions.Any(call => CalledRoutine(call)?.Name == nameof(OutRoutines.PairDeconstruct))
            ? PairAddresses(body)
            : [];
        foreach (var call in body.Instructions)
        {
            if (CalledRoutine(call) is not { } routine) continue;

            // The pair routine takes the value of the local or argument and not its address.
            if (routine.Name != nameof(OutRoutines.PairDeconstruct))
            {
                yield return new Site(body, call, routine, null);
            }
            else if (pairs.TryGetValue(call, out var receiver))
            {
                yield return new Site(body, call, routine, receiver);
            }
        }
    }

    private static Dictionary<CilInstruction, CilInstruction> PairAddresses(CilMethodBody body)
    {
        Dictionary<CilInstruction, CilInstruction> addresses = new(ReferenceEqualityComparer.Instance);
        foreach (var expression in LiftedBody.Of(body).Expressions)
        {
            var match = PairOnAddress.Match(expression);
            if (match.IsSuccess) addresses[expression.Instruction] = match.GetCaptures(PairAddress)[0];
        }

        return addresses;
    }

    // A collection over a tuple that no template rebuilds stays on the host along with its calls.
    private static Routine? CalledRoutine(CilInstruction instruction)
    {
        if (instruction.OpCode.Code is not (CilCode.Call or CilCode.Callvirt)
            || instruction.Operand is not MemberReference
            {
                Parent: TypeSpecification { Signature: GenericInstanceTypeSignature generic },
                Signature: MethodSignature { HasThis: true } signature
            } member
            || generic.GenericType is TypeDefinition
            || (generic.TypeArguments.Any(FrameworkTuples.IsTuple)
                && ConstructedTypeCloner.TemplateOf(generic.GenericType) is null)
            || generic.GenericType.FullName is not { } type
            || !Routines.TryGetValue((type, member.Name?.ToString() ?? string.Empty), out var returned))
            return null;

        var (name, outs) = returned;
        var firstOut = signature.ParameterTypes.Count - outs;
        var takesOuts = firstOut >= 0
                        && signature.ParameterTypes
                            .Select((parameter, at) => (parameter is ByReferenceTypeSignature) == (at >= firstOut))
                            .All(matches => matches);

        return takesOuts ? new Routine(name, generic.TypeArguments) : null;
    }

    // Reads a pair's Key and Value straight into locals to handle `pair.Deconstruct(out key, out value)` without
    // writing through an address. Returns whether the site was handled.
    private static bool ReadPairInPlace(Site site)
    {
        var code = site.Body.Instructions;
        var at = code.IndexOf(site.Call);
        if (site.Routine.Name != nameof(OutRoutines.PairDeconstruct)
            || site.Receiver is not { } pair
            || at < 3
            || code[at - 3] != pair
            || code[at - 2] is not { OpCode.Code: CilCode.Ldloca or CilCode.Ldloca_S, Operand: CilLocalVariable key }
            || code[at - 1] is not { OpCode.Code: CilCode.Ldloca or CilCode.Ldloca_S, Operand: CilLocalVariable value }
            || site.Call.Operand is not IMethodDescriptor { DeclaringType: IMemberRefParent owner })
            return false;

        MemberReference Read(string name, int argument)
        {
            return new MemberReference(owner, name, MethodSignature.CreateInstance(
                new GenericParameterSignature(GenericParameterType.Type, argument)));
        }

        code[at - 2].Become(CilOpCodes.Call, Read("get_Key", 0));
        code[at - 1].Become(CilOpCodes.Stloc, key);
        site.Call.Become(pair.OpCode, pair.Operand);
        code.InsertRange(at + 1, [
            new CilInstruction(CilOpCodes.Call, Read("get_Value", 1)),
            new CilInstruction(CilOpCodes.Stloc, value)
        ]);
        site.Body.Instructions.CalculateOffsets();

        return true;
    }

    private sealed record Routine(string Name, IList<TypeSignature> Arguments);

    private sealed record Site(CilMethodBody Body, CilInstruction Call, Routine Routine, CilInstruction? Receiver);
}
