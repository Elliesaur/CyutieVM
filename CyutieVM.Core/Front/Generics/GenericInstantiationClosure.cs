using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;

namespace CyutieVM.Core.Front.Generics;

/// <summary>Finds every generic instantiation in the compiled methods.</summary>
internal static class GenericInstantiationClosure
{
    /// <summary>The recursion depth limit of generic instantiation.</summary>
    public const int MaxDepth = 64;

    /// <summary>
    ///     Returns each instantiation reachable from the bodies of <paramref name="seedMethods" /> once in discovery
    ///     order.
    /// </summary>
    public static IReadOnlyList<Instantiation> Discover(IEnumerable<MethodDefinition> seedMethods)
    {
        var discovered = new List<Instantiation>();
        var seen = new HashSet<Instantiation>();
        var queue = new Queue<(Instantiation Instantiation, int Depth)>();

        void TryEnqueue(Instantiation instantiation, int depth)
        {
            if (depth > MaxDepth) return;
            if (!seen.Add(instantiation)) return;
            discovered.Add(instantiation);
            queue.Enqueue((instantiation, depth));
        }

        void ScanTypeSignature(TypeSignature? sig, int depth)
        {
            switch (sig)
            {
                case GenericInstanceTypeSignature gi:
                    if (gi.GenericType is TypeDefinition openTypeDef)
                        TryEnqueue(new Instantiation(openTypeDef, [.. gi.TypeArguments]), depth);
                    foreach (var arg in gi.TypeArguments) ScanTypeSignature(arg, depth);
                    break;
                case TypeSpecificationSignature spec:
                    ScanTypeSignature(spec.BaseType, depth);
                    break;
                case FunctionPointerTypeSignature { Signature: { } fpsig }:
                    ScanTypeSignature(fpsig.ReturnType, depth);
                    foreach (var parameter in fpsig.ParameterTypes) ScanTypeSignature(parameter, depth);
                    break;
            }
        }

        void ScanDeclaringType(ITypeDescriptor? declaringType, int depth)
        {
            if (declaringType is TypeSpecification { Signature: { } sig })
                ScanTypeSignature(sig, depth);
        }

        void ScanMethodOperand(IMethodDescriptor? descriptor, int depth)
        {
            switch (descriptor)
            {
                case MethodSpecification ms:
                    // Only a method defined in this module is enqueued.
                    if (ms.Method is MethodDefinition openMethodDef && ms.Signature is { } gsig)
                        TryEnqueue(new Instantiation(openMethodDef, [.. gsig.TypeArguments]), depth);
                    if (ms.Signature is { } sig2)
                        foreach (var arg in sig2.TypeArguments)
                            ScanTypeSignature(arg, depth);
                    ScanDeclaringType(ms.Method?.DeclaringType, depth);
                    break;
                case MemberReference mr:
                    ScanDeclaringType(mr.DeclaringType, depth);
                    break;
            }
        }

        void ScanFieldOperand(IFieldDescriptor? descriptor, int depth)
        {
            if (descriptor is MemberReference mr) ScanDeclaringType(mr.DeclaringType, depth);
        }

        void ScanMethodBody(MethodDefinition method, int depth)
        {
            if (method.CilMethodBody is not { } body) return;
            foreach (var ins in body.Instructions)
                switch (ins.Operand)
                {
                    case MethodSpecification ms: ScanMethodOperand(ms, depth); break;
                    case MemberReference { Signature: MethodSignature } mr: ScanMethodOperand(mr, depth); break;
                    case MemberReference { Signature: FieldSignature } mr: ScanFieldOperand(mr, depth); break;
                    case TypeSpecification spec: ScanTypeSignature(spec.Signature, depth); break;
                    case StandAloneSignature { Signature: MethodSignature calli }:
                        ScanTypeSignature(calli.ReturnType, depth);
                        foreach (var parameter in calli.ParameterTypes) ScanTypeSignature(parameter, depth);
                        break;
                    case IMethodDescriptor md: ScanMethodOperand(md, depth); break;
                    case IFieldDescriptor fd: ScanFieldOperand(fd, depth); break;
                }
        }

        foreach (var seed in seedMethods) ScanMethodBody(seed, 0);

        while (queue.Count > 0)
        {
            var (instantiation, depth) = queue.Dequeue();
            if (depth >= MaxDepth) continue;

            switch (instantiation.Def)
            {
                case TypeDefinition typeDef:
                {
                    // A class's generic base is part of every object of the class.
                    var context = instantiation.Context;
                    if (typeDef.BaseType is TypeSpecification { Signature: { } baseType })
                        ScanTypeSignature(baseType.InstantiateGenericTypes(context), depth + 1);

                    foreach (var field in typeDef.Fields)
                    {
                        if (field.IsStatic || field.Signature is not { } fsig) continue;
                        var substituted = fsig.FieldType.InstantiateGenericTypes(context);
                        ScanTypeSignature(substituted, depth + 1);
                    }

                    break;
                }
                case MethodDefinition methodDef:
                    ScanMethodBody(methodDef, depth + 1);
                    break;
            }
        }

        return discovered;
    }
}
