using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;

namespace CyutieVM.Core.Compile.Calls;

/// <summary>
///     Finds the delegate types named as a type argument of a generic type or method the program defines.
/// </summary>
internal static class GenericArguments
{
    public static void Collect(IReadOnlyList<MethodDefinition> bodies, DelegateHolders holders, HashSet<string> names)
    {
        var reader = new Reader(holders, names);
        var seen = new HashSet<TypeDefinition>(ReferenceEqualityComparer.Instance);

        foreach (var method in bodies)
        {
            reader.ReadMethod(method.Signature);
            if (method.DeclaringType is { } owner && seen.Add(owner)) reader.ReadDefinition(owner);

            if (method.CilMethodBody is not { } body) continue;

            foreach (var local in body.LocalVariables) reader.ReadType(local.VariableType);
            foreach (var instruction in body.Instructions) reader.Read(instruction);
        }
    }

    private sealed class Reader
    {
        private readonly DelegateHolders _holders;
        private readonly HashSet<string> _names;

        public Reader(DelegateHolders holders, HashSet<string> names)
        {
            _holders = holders;
            _names = names;
        }

        public void Read(CilInstruction instruction)
        {
            switch (instruction.Operand)
            {
                case MethodSpecification specification:
                    ReadSpecification(specification);
                    break;
                case MemberReference reference:
                    ReadDescriptor(reference.DeclaringType);
                    if (reference.Signature is MethodSignature method) ReadMethod(method);
                    else if (reference.Signature is FieldSignature field) ReadType(field.FieldType);
                    break;
                case TypeSpecification { Signature: { } type }:
                    ReadType(type);
                    break;
                case StandAloneSignature { Signature: MethodSignature call }:
                    ReadMethod(call);
                    break;
            }
        }

        public void ReadDefinition(TypeDefinition type)
        {
            ReadDescriptor(type.BaseType);
            foreach (var implemented in type.Interfaces) ReadDescriptor(implemented.Interface);
            foreach (var field in type.Fields) ReadType(field.Signature?.FieldType);
        }

        public void ReadMethod(MethodSignature? signature)
        {
            if (signature is null) return;

            ReadType(signature.ReturnType);
            foreach (var parameter in signature.ParameterTypes) ReadType(parameter);
        }

        public void ReadType(TypeSignature? type)
        {
            switch (type)
            {
                case GenericInstanceTypeSignature instance:
                    foreach (var argument in instance.TypeArguments)
                    {
                        if (instance.GenericType is TypeDefinition) _holders.Collect(argument, _names);
                        ReadType(argument);
                    }

                    break;
                case TypeSpecificationSignature wrapper:
                    ReadType(wrapper.BaseType);
                    break;
            }
        }

        private void ReadSpecification(MethodSpecification specification)
        {
            if (specification.Signature is { } generic)
            {
                var fromProgram = IsProgramType(specification.Method?.DeclaringType);
                foreach (var argument in generic.TypeArguments)
                {
                    if (fromProgram) _holders.Collect(argument, _names);
                    ReadType(argument);
                }
            }

            if (specification.Method is MemberReference inner)
            {
                ReadDescriptor(inner.DeclaringType);
                ReadMethod(inner.Signature as MethodSignature);
            }
        }

        private void ReadDescriptor(ITypeDescriptor? type)
        {
            if (type is TypeSpecification { Signature: { } signature }) ReadType(signature);
        }

        private static bool IsProgramType(ITypeDescriptor? type)
        {
            return type is TypeDefinition
                   || type is TypeSpecification { Signature: GenericInstanceTypeSignature { GenericType: TypeDefinition } };
        }
    }
}
