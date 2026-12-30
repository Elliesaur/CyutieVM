using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using CyutieVM.Core.Compile.Calls;
using CyutieVM.Core.Compile.Layout;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Front.Ssa;
using CyutieVM.Core.Select.Lowering;

namespace CyutieVM.Core.Compile;

// A clone with an open type operand is refused and gets no program slot.
internal sealed partial class Compiler
{
    private static bool IsFullyConcrete(TypeSignature type)
    {
        return type switch
        {
            GenericParameterSignature => false,
            GenericInstanceTypeSignature gi => gi.TypeArguments.All(IsFullyConcrete),
            TypeSpecificationSignature spec => IsFullyConcrete(spec.BaseType),
            // A function pointer signature can still refer to an open parameter and the arm above misses it.
            FunctionPointerTypeSignature fnptr =>
                IsFullyConcrete(fnptr.Signature.ReturnType) && fnptr.Signature.ParameterTypes.All(IsFullyConcrete),
            _ => true
        };
    }

    private static bool HasOpenGenericOperand(MethodDefinition clone)
    {
        if (clone.CilMethodBody is not { } body) return false;

        static bool TypeOpen(TypeSignature? sig)
        {
            return sig is not null && !IsFullyConcrete(sig);
        }

        static bool DeclaringTypeOpen(ITypeDescriptor? declaringType)
        {
            return declaringType is TypeSpecification { Signature: { } sig } && TypeOpen(sig);
        }

        static bool MethodOpen(IMethodDescriptor? descriptor)
        {
            return descriptor switch
            {
                MethodSpecification ms => MethodOpen(ms.Method) ||
                                          (ms.Signature is { } gsig && gsig.TypeArguments.Any(TypeOpen)),
                MemberReference { Signature: MethodSignature msig } mr =>
                    DeclaringTypeOpen(mr.DeclaringType) || TypeOpen(msig.ReturnType) ||
                    msig.ParameterTypes.Any(TypeOpen),
                IMethodDescriptor md when md.Signature is { } sig =>
                    TypeOpen(sig.ReturnType) || sig.ParameterTypes.Any(TypeOpen),
                _ => false
            };
        }

        static bool FieldOpen(IFieldDescriptor? descriptor)
        {
            return descriptor switch
            {
                MemberReference { Signature: FieldSignature fsig } mr => DeclaringTypeOpen(mr.DeclaringType) ||
                                                                         TypeOpen(fsig.FieldType),
                IFieldDescriptor fd when fd.Signature is { } sig => TypeOpen(sig.FieldType),
                _ => false
            };
        }

        foreach (var ins in body.Instructions)
        {
            var open = ins.Operand switch
            {
                MethodSpecification ms => MethodOpen(ms),
                MemberReference { Signature: MethodSignature } mr => MethodOpen(mr),
                MemberReference { Signature: FieldSignature } mr => FieldOpen(mr),
                TypeSpecification ts => TypeOpen(ts
                    .Signature),
                StandAloneSignature { Signature: MethodSignature calli } =>
                    TypeOpen(calli.ReturnType) || calli.ParameterTypes.Any(TypeOpen),
                TypeSignature sig => TypeOpen(sig),
                IMethodDescriptor md => MethodOpen(md),
                IFieldDescriptor fd => FieldOpen(fd),
                _ => false
            };
            if (open) return true;
        }

        return false;
    }

    private bool CanSpecialize(
        MethodDefinition candidate,
        IReadOnlyDictionary<int, TypeShape> typeShapes,
        IReadOnlyDictionary<TypeDefinition, TypeShape> objectShapes)
    {
        // This runs first because the probe below cannot notice a leftover open generic operand.
        if (HasOpenGenericOperand(candidate))
            return false;

        if (HostPointers.Refusal(candidate) is not null)
            return false;

        // The convention layout cannot drop a clone later. A candidate whose arguments cannot be sized has to be
        // declined here.
        try
        {
            ArgumentSlotsOf(candidate);
        }
        catch (UnsupportedIlException)
        {
            return false;
        }

        try
        {
            // Building the CFG and SSA does not prove that every opcode lowers. Each block is lowered to check that.
            var cfg = EchoCfg.Build(candidate);
            var ssa = SsaBuilder.Build(cfg);

            // A placeholder convention is enough for the cells the probe needs.
            var probeConvention = CallConventionSelector.For(
                0, _options.Seed, ArgumentSlotsOf(candidate), _options.Registers);
            var probeFrame = FrameLayoutPlanner.Plan(
                candidate, cfg, ssa, probeConvention, probeConvention, null,
                receiversReadTheFrame: _engine.Accepts.CatchReadsFrame);

            foreach (var block in cfg.Blocks)
                BlockLowerer.Lower(
                    block, ssa,
                    new CompileContext
                    {
                        Seed = _options.Seed,
                        Registers = _options.Registers,
                        TypeShapes = typeShapes,
                        ObjectShapes = objectShapes,
                        Externals = new ExternalResolver(_options.Boundary),
                        Boundary = _options.Boundary,
                        Constants = new ConstantPool(),
                        Statics = _statics,

                        Memory = _options.Memory,
                        Engine = _engine,
                        Geometry = _engine.GeometryOf(_statics, probeConvention),
                        Elements = _elements,
                        DisableChecks = _options.DisableRuntimeChecks,
                        Method = candidate,
                        ReturnBufferOffsets = probeFrame.ReturnBufferOffsets,
                        MemoryBackedSlotOffsets = probeFrame.MemoryBackedSlotOffsets
                    });
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }
}
