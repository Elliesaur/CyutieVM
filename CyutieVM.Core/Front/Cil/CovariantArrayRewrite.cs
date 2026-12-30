using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Front.Cil.Patterns;
using CyutieVM.Core.Front.Collections;
using CyutieVM.Core.Front.Rewriting;
using CyutieVM.Core.Front.Text;

namespace CyutieVM.Core.Front.Cil;

/// <summary>
///     Copies an array of another reference type into a new object array where the program passes it as
///     <c>object[]</c>.
/// </summary>
internal sealed class CovariantArrayRewrite : SiteRewrite<CovariantArrayRewrite.Site>, IInputRewrite
{
    private const string HostName = "ObjectArrays";

    private TypeDefinition? _host;

    /// <summary>Determines whether the build makes arrays of objects the host's.</summary>
    public bool IsEnabled(RewriteContext context)
    {
        return HostObjectArrays.Decide(context);
    }

    protected override bool MayHold(RewriteContext context, CilMethodBody body)
    {
        return body.Instructions.Any(instruction => Taken(body, instruction).Count > 0);
    }

    // Matches an array of another reference type that is consumed where an array of objects is declared.
    protected override IEnumerable<Site> Sites(RewriteContext context, LiftedBody body)
    {
        foreach (var consumer in body.Body.Instructions)
        foreach (var depth in Taken(body.Body, consumer))
        foreach (var producer in body.Stack.Producers(consumer, depth) ?? [])
            if (Produced(producer, body.Body) is SzArrayTypeSignature { BaseType: var element }
                && element is { IsValueType: false, ElementType: not (ElementType.Object or ElementType.Var
                    or ElementType.MVar) })
                yield return new Site(producer, element);
    }

    protected override void Rewrite(RewriteContext context, CilMethodBody body, Site site)
    {
        _host ??= RoutineCloner.Add(context.Module, HostName, typeof(ObjectArrays),
            new HashSet<string>([nameof(ObjectArrays.FromCovariant)], StringComparer.Ordinal));
        var copy = RoutineCloner.FindMethod(_host, nameof(ObjectArrays.FromCovariant));

        body.Instructions.Insert(body.Instructions.IndexOf(site.Producer) + 1,
            new CilInstruction(CilOpCodes.Call, copy.MakeGenericInstanceMethod([site.Element])));
    }

    // The stack depths at which an instruction takes a value declared as an array of objects.
    private static List<int> Taken(CilMethodBody body, CilInstruction instruction)
    {
        List<int> depths = [];
        switch (instruction.OpCode.Code)
        {
            case CilCode.Call or CilCode.Callvirt or CilCode.Newobj
                when instruction.Operand is IMethodDescriptor { Signature: { } signature } callee:
                var context = GenericContext.FromMethod(callee);
                for (var at = 0; at < signature.ParameterTypes.Count; at++)
                    if (IsObjectArray(signature.ParameterTypes[at].InstantiateGenericTypes(context)))
                        depths.Add(signature.ParameterTypes.Count - 1 - at);
                break;

            case CilCode.Stfld or CilCode.Stsfld
                when instruction.Operand is IFieldDescriptor { Signature.FieldType: var field } && IsObjectArray(field):
            case CilCode.Ret when IsObjectArray(body.Owner?.Signature?.ReturnType):
                depths.Add(0);
                break;

            default:
                var stored = instruction.IsStloc()
                    ? instruction.GetLocalVariable(body.LocalVariables).VariableType
                    : instruction.IsStarg()
                        ? instruction.GetParameter(body.Owner!.Parameters).ParameterType
                        : null;
                if (IsObjectArray(stored)) depths.Add(0);
                break;
        }

        return depths;
    }

    // The return type is instantiated for the call to make Array.Empty<object>() give an array of objects.
    private static TypeSignature? Produced(CilInstruction producer, CilMethodBody body)
    {
        return producer is { OpCode.Code: CilCode.Call or CilCode.Callvirt, Operand: IMethodDescriptor callee }
               && callee.Signature is { } signature
            ? signature.ReturnType.InstantiateGenericTypes(GenericContext.FromMethod(callee))
            : StackProducers.TypeOf(producer, body);
    }

    private static bool IsObjectArray(TypeSignature? type)
    {
        return type is SzArrayTypeSignature { BaseType.ElementType: ElementType.Object };
    }

    internal sealed record Site(CilInstruction Producer, TypeSignature Element);
}
