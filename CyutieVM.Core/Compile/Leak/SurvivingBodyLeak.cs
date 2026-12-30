using AsmResolver.DotNet;

namespace CyutieVM.Core.Compile.Leak;

internal sealed class SurvivingBodyLeak : TypeLeakReader
{
    public override TypeLeakSource Source => TypeLeakSource.SurvivingBody;

    public override IReadOnlySet<string> Read(ProtectedProgram program)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var fallback in program.Fallbacks)
        {
            var method = fallback.Method;
            if (method.Signature is { } signature)
            {
                Name(names, signature.ReturnType);
                foreach (var parameter in signature.ParameterTypes) Name(names, parameter);
            }

            Name(names, method.DeclaringType);
            if (method.CilMethodBody is not { } body) continue;

            foreach (var local in body.LocalVariables) Name(names, local.VariableType);
            foreach (var instruction in body.Instructions) NameOperand(names, instruction.Operand);
        }

        return names;
    }

    private static void NameOperand(ISet<string> into, object? operand)
    {
        switch (operand)
        {
            case ITypeDefOrRef type:
                Name(into, type);
                return;
            case IMethodDescriptor method:
                Name(into, method.DeclaringType);
                if (method.Signature is not { } signature) return;
                Name(into, signature.ReturnType);
                foreach (var parameter in signature.ParameterTypes) Name(into, parameter);
                return;
            case IFieldDescriptor field:
                Name(into, field.DeclaringType);
                Name(into, field.Signature?.FieldType);
                return;
            default:
                return;
        }
    }
}
