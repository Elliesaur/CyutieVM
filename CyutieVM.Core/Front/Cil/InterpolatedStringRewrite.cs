using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Front.Cil.Extensions;
using CyutieVM.Core.Front.Cil.Patterns;
using CyutieVM.Core.Front.Generics;
using CyutieVM.Core.Front.Memory;
using CyutieVM.Core.Front.Metadata;
using CyutieVM.Core.Front.Metadata.Extensions;
using CyutieVM.Core.Front.Rewriting;

namespace CyutieVM.Core.Front.Cil;

/// <summary>Rewrites the code the C# compiler emits for an interpolated string into string builder calls.</summary>
internal sealed class InterpolatedStringRewrite : IInputRewrite
{
    private readonly bool _lowersGeneric;

    /// <summary>
    ///     Creates the rewrite. Unless <paramref name="lowersGeneric" /> is set it leaves bodies whose hole types a
    ///     later rewrite decides.
    /// </summary>
    public InterpolatedStringRewrite(bool lowersGeneric)
    {
        _lowersGeneric = lowersGeneric;
    }

    public void Apply(RewriteContext context)
    {
        var module = context.Module;

        var builder = new StringBuilderReferences(module);
        foreach (var type in module.GetAllTypes())
        foreach (var method in type.Methods)
            if (method.CilMethodBody is { } body
                && (_lowersGeneric || (!InGenericScope(method) && !HoldsRebuiltHole(body))))
                Rewrite(body, builder);
    }

    // Nullables and value tuples may be rebuilt as module structs and their holes are then written as those structs.
    private static bool HoldsRebuiltHole(CilMethodBody body)
    {
        return body.Instructions.Any(instruction =>
            instruction.Operand is MethodSpecification
            {
                Name.Value: "AppendFormatted", Signature.TypeArguments: [var hole]
            } formatted
            && IsHandler(formatted.DeclaringType)
            && (IsNullable(hole) || FrameworkTuples.IsTuple(hole)));
    }

    private static bool IsNullable(TypeSignature type)
    {
        return type is GenericInstanceTypeSignature { GenericType: var open } && open.IsTypeOf("System", "Nullable`1");
    }

    // A generic parameter hole can only be written once an instantiation gives its type.
    private static bool InGenericScope(MethodDefinition method)
    {
        if (method.GenericParameters.Count > 0) return true;

        for (var type = method.DeclaringType; type is not null; type = type.DeclaringType)
            if (type.GenericParameters.Count > 0)
                return true;

        return false;
    }

    private static bool IsHandler(ITypeDescriptor? type)
    {
        return type?.IsTypeOf("System.Runtime.CompilerServices", "DefaultInterpolatedStringHandler") == true;
    }

    private static void Rewrite(CilMethodBody body, StringBuilderReferences builder)
    {
        var handlers = body.LocalVariables
            .Where(local => IsHandler(local.VariableType))
            .ToList();

        if (handlers.Count == 0) return;

        body.Instructions.ExpandMacros();
        var stack = LiftedBody.Of(body).Stack;
        foreach (var handler in handlers)
        {
            if (Plan(stack, handler, builder) is not { } edits) continue;

            // Apply from last to first because each insertion shifts the later indices of the plan.
            for (var edit = edits.Count - 1; edit >= 0; edit--) edits[edit]();
            handler.VariableType = builder.BuilderType;
            body.Instructions.CalculateOffsets();
            stack.Invalidate();
        }

        body.Instructions.OptimizeMacros();
    }

    private static List<Action>? Plan(StackProducers stack, CilLocalVariable handler, StringBuilderReferences builder)
    {
        var instructions = stack.Body.Instructions;
        CilLocalVariable? provider = null;
        List<Action> edits = [];

        for (var index = 0; index < instructions.Count; index++)
        {
            var instruction = instructions[index];

            if (Addresses(instruction, handler))
            {
                if (ConsumingCall(stack, index) is not { } use) return null;

                // C# reuses a handler local across interpolations. Each construction sets the provider again.
                if (use.Call.Name == ".ctor")
                    provider = use.Call.Signature?.ParameterTypes.Count == 3 ? SpilledProvider(stack, index) : null;

                var plan = PlanCall(new AppendSite(stack, handler, provider, index, use.Index), use.Call, builder);
                if (plan is null) return null;

                edits.Add(plan);
                continue;
            }

            if (instruction.IsStloc()
                && ReferenceEquals(instruction.Operand, handler))
            {
                var plan = PlanConstruction(stack, index, builder, out provider);
                if (plan is null) return null;

                edits.Add(plan);
                continue;
            }

            if (Mentions(instruction, handler)) return null;
        }

        return edits;
    }

    // string.Create keeps its provider in a local that it passes to itself and to the handler's constructor.
    private static CilLocalVariable? SpilledProvider(StackProducers stack, int receiverIndex)
    {
        var instructions = stack.Body.Instructions;
        if (receiverIndex < 2 || instructions[receiverIndex - 1].Operand is not CilLocalVariable provider) return null;

        var store = instructions[receiverIndex - 2];
        return Loads(instructions[receiverIndex - 1], provider)
               && store.IsStloc() && ReferenceEquals(store.Operand, provider)
               && PushesCulture(stack.Find(store, 0))
            ? provider
            : null;
    }

    // Returns the provider only if every store to its local is a culture.
    private static CilLocalVariable? LoadedCulture(StackProducers stack, CilInstruction load)
    {
        if (load.Operand is not CilLocalVariable provider || !Loads(load, provider)) return null;

        var stores = stack.Body.Instructions.Where(one => one.IsStloc() && ReferenceEquals(one.Operand, provider));

        return stores.All(store => PushesCulture(stack.Find(store, 0))) ? provider : null;
    }

    // A culture provides no custom formatter. A custom formatter would format every hole itself.
    private static bool PushesCulture(CilInstruction? instruction)
    {
        ITypeDescriptor? type = instruction?.Operand switch
        {
            IMethodDescriptor constructor when instruction.OpCode.Code == CilCode.Newobj => constructor.DeclaringType,
            IMethodDescriptor method => method.Signature?.ReturnType,
            IFieldDescriptor field => field.Signature?.FieldType,
            CilLocalVariable local => local.VariableType,
            _ => null
        };

        return type?.IsTypeOf("System.Globalization", "CultureInfo") == true;
    }

    // The literal length becomes the builder's capacity and the hole count is dropped. A provider argument is dropped
    // here and passed to the call that reads the text.
    private static Action? PlanConstruction(
        StackProducers stack, int storeIndex, StringBuilderReferences builder, out CilLocalVariable? provider)
    {
        provider = null;
        if (storeIndex < 1) return null;

        var construction = stack.Body.Instructions[storeIndex - 1];
        if (construction.OpCode.Code != CilCode.Newobj
            || construction.Operand is not IMethodDescriptor { Signature.ParameterTypes.Count: 2 or 3 } called
            || !IsHandler(called.DeclaringType))
            return null;

        // A provider is the last argument above the two counts.
        var given = called.Signature!.ParameterTypes.Count - 2;
        var load = given == 1 ? stack.Find(construction, 0) : null;
        var culture = load is null ? null : LoadedCulture(stack, load);
        if (given == 1 && culture is null) return null;

        if (stack.Find(construction, given) is not { } holes || !holes.IsLdcI4()
            || stack.Find(construction, given + 1) is not { } literal || !literal.IsLdcI4())
            return null;

        provider = culture;

        return () =>
        {
            holes.Become(CilOpCodes.Nop, null);
            load?.Become(CilOpCodes.Nop, null);
            construction.Become(CilOpCodes.Newobj, builder.Construct);
        };
    }

    private static Action? PlanCall(AppendSite site, IMethodDescriptor call, StringBuilderReferences builder)
    {
        var instructions = site.Instructions;
        var name = call.Name?.ToString();
        if (name == ".ctor")
        {
            // Matches the address, the literal length, the hole count, an optional provider and the call.
            var arguments = site.Provider is null ? 2 : 3;
            if (call.Signature?.ParameterTypes.Count != arguments) return null;
            if (site.CallIndex != site.ReceiverIndex + 1 + arguments) return null;
            if (!instructions[site.ReceiverIndex + 1].IsLdcI4()) return null;
            if (!instructions[site.ReceiverIndex + 2].IsLdcI4()) return null;
            if (site.Provider is not null && !Loads(instructions[site.ReceiverIndex + 3], site.Provider)) return null;

            return () =>
            {
                instructions[site.CallIndex].Become(CilOpCodes.Newobj, builder.Construct);
                instructions.Insert(site.CallIndex + 1, new CilInstruction(CilOpCodes.Stloc, site.Handler));
                for (var index = site.ReceiverIndex + 2; index < site.CallIndex; index++)
                    instructions[index].Become(CilOpCodes.Nop, null);
                instructions[site.ReceiverIndex].Become(CilOpCodes.Nop, null);
            };
        }

        if (name is "ToStringAndClear" or "Create")
        {
            // The builder does not need the provider that string.Create also takes.
            var provider = name == "Create" ? site.Argument(1) : null;
            if (name == "Create" && !Loads(provider, site.Provider)) return null;

            return () =>
            {
                provider?.Become(CilOpCodes.Nop, null);
                instructions[site.ReceiverIndex].Become(CilOpCodes.Ldloc, site.Handler);
                instructions[site.CallIndex].Become(CilOpCodes.Callvirt, builder.ToStringOf);
            };
        }

        if (name == "AppendLiteral")
            return builder.Append(builder.StringType) is { } appendLiteral
                ? () => site.Append(appendLiteral, [])
                : null;

        return name == "AppendFormatted" && Hole(site, call) is { } hole
            ? PlanHoleAppend(site, call, hole, builder)
            : null;
    }

    // The C# compiler pushes a hole's alignment and format as constants directly before the call.
    private static FormattedHole? Hole(AppendSite site, IMethodDescriptor call)
    {
        var declared = call is MethodSpecification specification ? specification.Method : call;
        if (declared?.Signature?.ParameterTypes is not { Count: >= 1 and <= 3 } parameters) return null;

        var alignment = 0;
        string? format = null;
        var first = site.CallIndex;
        for (var index = parameters.Count - 1; index >= 1; index--)
        {
            var pushed = site.Instructions[--first];
            if (index == parameters.Count - 1 && parameters[index].ElementType == ElementType.String
                                              && pushed.OpCode.Code is CilCode.Ldstr or CilCode.Ldnull)
                format = pushed.Operand as string;
            else if (index == 1 && parameters[index].ElementType == ElementType.I4 && pushed.IsLdcI4()
                     && pushed.GetLdcI4Constant() != int.MinValue)
                alignment = pushed.GetLdcI4Constant();
            else
                return null;
        }

        return first > site.ReceiverIndex + 1
            ? new FormattedHole { Alignment = alignment, Format = format, First = first }
            : null;
    }

    // A hole with no format, width or provider takes the builder's own append. Any other is formatted to text like the
    // handler does and padded to the width.
    private static Action? PlanHoleAppend(
        AppendSite site, IMethodDescriptor call, FormattedHole hole, StringBuilderReferences builder)
    {
        var value = call is MethodSpecification specification
            ? specification.Signature?.TypeArguments is [{ } single] ? single : null
            : call.Signature?.ParameterTypes[0];
        if (value is null || builder.Append(builder.StringType) is not { } appendString) return null;

        var plain = IsUnformattableClass(value) ? builder.ObjectType : value;
        if (hole.First == site.CallIndex && site.Provider is null && builder.Append(plain) is { } append)
            return () => site.Append(append, []);

        Func<List<CilInstruction>>? formatting = value switch
        {
            _ when value.ToTypeDefOrRef() is TypeDefinition { IsEnum: true } enumType
                => FormatEnum(site, enumType, hole.Format, builder),
            _ when value.ToTypeDefOrRef()?.ResolveDefinition() is { IsEnum: true }
                => () => FormatFrameworkEnum(value, hole.Format, builder),
            { IsValueType: true } when builder.TextOf(value) is { } text
                => () => FormatValue(site, value, text, hole.Format, site.LoadProvider()),
            { IsValueType: true } when value.ToTypeDefOrRef() is TypeDefinition own && OwnText(own) is { } ownText
                => () => FormatValue(site, value, ownText, hole.Format, site.LoadProvider()),
            { IsValueType: true } when value.ToTypeDefOrRef() is TypeDefinition own && !IsFormattable(own)
                => () => FormatOwnValue(site, value, builder),
            { IsValueType: true } => null,
            { IsValueType: false } when value.ToTypeDefOrRef() is not TypeDefinition
                => FormatHostObject(site, value, hole, builder),
            _ when IsUnformattableClass(value) => () => FormatOwnObject(site, value, builder),
            _ => null
        };
        if (formatting is null) return null;

        return () =>
        {
            for (var index = hole.First; index < site.CallIndex; index++)
                site.Instructions[index].Become(CilOpCodes.Nop, null);

            var text = formatting();
            if (hole.Alignment != 0)
            {
                text.Add(CilInstruction.CreateLdcI4(Math.Abs(hole.Alignment)));
                text.Add(new CilInstruction(CilOpCodes.Callvirt,
                    hole.Alignment > 0 ? builder.PadLeft : builder.PadRight));
            }

            site.Append(appendString, text);
        };
    }

    // An enum of this module writes its name or its number. "D" writes decimal and "X" writes hexadecimal with two
    // digits per byte. Enum uses the current culture for the number and ignores the provider.
    private static Func<List<CilInstruction>>? FormatEnum(
        AppendSite site, TypeDefinition enumType, string? format, StringBuilderReferences builder)
    {
        if (format is null or "G" or "g")
            return () => FormatOwnValue(site, enumType.ToTypeSignature(), builder);

        var underlying = enumType.GetEnumUnderlyingType();
        var number = format switch
        {
            "D" or "d" => "D",
            "X" or "x" => underlying?.ElementType switch
            {
                ElementType.I1 or ElementType.U1 => "X2",
                ElementType.I2 or ElementType.U2 => "X4",
                ElementType.I4 or ElementType.U4 => "X8",
                ElementType.I8 or ElementType.U8 => "X16",
                _ => null
            },
            _ => null
        };
        if (underlying is null || number is null || builder.TextOf(underlying) is not { } text) return null;

        return () => FormatValue(site, underlying, text, number, new CilInstruction(CilOpCodes.Ldnull));
    }

    // A program struct formats its own text and no host call receives it. Calling an undeclared method on it would be a
    // constrained call that needs a pointer.
    private static List<CilInstruction> FormatOwnValue(
        AppendSite site, TypeSignature value, StringBuilderReferences builder)
    {
        var spill = site.Body.Declare(new CilLocalVariable(value));

        return
        [
            new(CilOpCodes.Stloc, spill),
            new(CilOpCodes.Ldloca, spill),
            new(CilOpCodes.Constrained, value.ToTypeDefOrRef()),
            new(CilOpCodes.Callvirt, builder.ObjectToString)
        ];
    }

    private static List<CilInstruction> FormatValue(
        AppendSite site, TypeSignature value, IMethodDescriptor text, string? format, CilInstruction provider)
    {
        var spill = site.Body.Declare(new CilLocalVariable(value));
        List<CilInstruction> formatting =
        [
            new(CilOpCodes.Stloc, spill),
            new(CilOpCodes.Ldloca, spill)
        ];

        if (text.Signature is MethodSignature { ParameterTypes.Count: 2 })
        {
            formatting.Add(format is null
                ? new CilInstruction(CilOpCodes.Ldnull)
                : new CilInstruction(CilOpCodes.Ldstr, format));
            formatting.Add(provider);
        }

        formatting.Add(new CilInstruction(CilOpCodes.Call, text));
        return formatting;
    }

    // A framework enum formats itself with the format and ignores the provider.
    private static List<CilInstruction> FormatFrameworkEnum(
        TypeSignature value, string? format, StringBuilderReferences builder)
    {
        return
        [
            new(CilOpCodes.Box, value.ToTypeDefOrRef()),
            format is null ? new CilInstruction(CilOpCodes.Ldnull) : new CilInstruction(CilOpCodes.Ldstr, format),
            new(CilOpCodes.Callvirt, builder.EnumText)
        ];
    }

    // A host reference may be formattable and is written by composite formatting to apply the format and provider. A
    // format that contains a brace would end the format item.
    private static Func<List<CilInstruction>>? FormatHostObject(
        AppendSite site, TypeSignature value, FormattedHole hole, StringBuilderReferences builder)
    {
        if (value.ElementType == ElementType.String || hole.Format is null && site.Provider is null)
            return () => [new CilInstruction(CilOpCodes.Call, builder.ObjectText)];

        if (hole.Format is { } format && format.AsSpan().IndexOfAny('{', '}') >= 0) return null;

        var composite = hole.Format is null ? "{0}" : "{0:" + hole.Format + "}";
        return () =>
        {
            var spill = site.Body.Declare(new CilLocalVariable(value));
            return
            [
                new(CilOpCodes.Stloc, spill),
                site.LoadProvider(),
                new(CilOpCodes.Ldstr, composite),
                new(CilOpCodes.Ldloc, spill),
                new(CilOpCodes.Call, builder.FormatOne)
            ];
        };
    }

    // A program object produces its own text and null produces nothing.
    private static List<CilInstruction> FormatOwnObject(
        AppendSite site, TypeSignature value, StringBuilderReferences builder)
    {
        var spill = site.Body.Declare(new CilLocalVariable(value));
        var none = new CilInstruction(CilOpCodes.Ldstr, "");
        var written = new CilInstruction(CilOpCodes.Nop);

        return
        [
            new(CilOpCodes.Stloc, spill),
            new(CilOpCodes.Ldloc, spill),
            new(CilOpCodes.Brfalse, new CilInstructionLabel(none)),
            new(CilOpCodes.Ldloc, spill),
            new(CilOpCodes.Callvirt, builder.ObjectToString),
            new(CilOpCodes.Br, new CilInstructionLabel(written)),
            none,
            written
        ];
    }

    private static bool IsUnformattableClass(TypeSignature type)
    {
        return type.ToTypeDefOrRef() is TypeDefinition { IsValueType: false } declared && !IsFormattable(declared);
    }

    private static bool IsFormattable(TypeDefinition type)
    {
        for (var level = type; level is not null; level = level.BaseType as TypeDefinition)
            if (level.Interfaces.Any(one => one.Interface?.IsTypeOf("System", "IFormattable") == true
                                            || one.Interface?.IsTypeOf("System", "ISpanFormattable") == true))
                return true;

        return false;
    }

    // A formattable program struct is formatted by its ToString that takes a format and a provider.
    private static MethodDefinition? OwnText(TypeDefinition own)
    {
        return IsFormattable(own) ? own.Methods.FirstOrDefault(IsFormattingToString) : null;
    }

    private static bool IsFormattingToString(MethodDefinition method)
    {
        return method is
               {
                   IsPublic: true, IsStatic: false, Name.Value: "ToString",
                   Signature.ParameterTypes: [{ ElementType: ElementType.String }, var provider]
               }
               && provider.IsTypeOf("System", "IFormatProvider");
    }

    private static bool Addresses(CilInstruction instruction, CilLocalVariable local)
    {
        return instruction.OpCode.Code is CilCode.Ldloca or CilCode.Ldloca_S
               && ReferenceEquals(instruction.Operand, local);
    }

    private static bool Mentions(CilInstruction instruction, CilLocalVariable local)
    {
        return ReferenceEquals(instruction.Operand, local);
    }

    private static bool Loads(CilInstruction? instruction, CilLocalVariable? local)
    {
        return local is not null && instruction?.OpCode.Code == CilCode.Ldloc
                                 && ReferenceEquals(instruction.Operand, local);
    }

    private static bool IsCreate(IMethodDescriptor call)
    {
        return call is { Name.Value: "Create" }
               && call.DeclaringType?.IsTypeOf("System", "String") == true
               && call.Signature?.ParameterTypes is [_, ByReferenceTypeSignature { BaseType: var handler }]
               && IsHandler(handler);
    }

    // The call that takes the handler's address as its receiver or as the last argument of string.Create.
    private static (IMethodDescriptor Call, int Index)? ConsumingCall(StackProducers stack, int receiverIndex)
    {
        var body = stack.Body;
        var instructions = body.Instructions;
        if (stack.Consumers(instructions[receiverIndex]) is not [{ } use]
            || use.Instruction.OpCode.Code is not (CilCode.Call or CilCode.Callvirt)
            || use.Instruction.Operand is not IMethodDescriptor called)
            return null;

        var receives = IsHandler(called.DeclaringType)
            ? stack.Pops(use.Instruction) == use.Depth + 1
            : IsCreate(called) && use.Depth == 0;
        var callIndex = instructions.IndexOf(use.Instruction);

        return receives && callIndex > receiverIndex && IsSelfContained(body, receiverIndex, callIndex)
            ? (called, callIndex)
            : null;
    }

    // A hole may contain control flow such as a cached lambda test. No jump may cross the window's edge and no
    // protected region may begin or end inside it.
    private static bool IsSelfContained(CilMethodBody body, int receiverIndex, int callIndex)
    {
        var instructions = body.Instructions;
        HashSet<int> inside = [];
        for (var index = receiverIndex + 1; index <= callIndex; index++) inside.Add(instructions[index].Offset);

        for (var index = 0; index < instructions.Count; index++)
        {
            var instruction = instructions[index];
            var within = index > receiverIndex && index <= callIndex;
            if (within && !(CilFlow.IsPlain(instruction) || CilFlow.IsPrefix(instruction) || IsJump(instruction)))
                return false;
            if (CilFlow.Targets(instruction).Any(target => inside.Contains(target) != within))
                return false;
        }

        return !body.ExceptionHandlers.Any(handler =>
            new[] { handler.TryStart, handler.TryEnd, handler.HandlerStart, handler.HandlerEnd, handler.FilterStart }
                .Any(edge => edge is not null && inside.Contains(edge.Offset)));
    }

    private static bool IsJump(CilInstruction instruction)
    {
        return instruction.OpCode.FlowControl is CilFlowControl.Branch or CilFlowControl.ConditionalBranch;
    }

    private sealed class AppendSite
    {
        private readonly StackProducers _stack;

        internal AppendSite(StackProducers stack, CilLocalVariable handler, CilLocalVariable? provider,
            int receiverIndex, int callIndex)
        {
            _stack = stack;
            Handler = handler;
            Provider = provider;
            ReceiverIndex = receiverIndex;
            CallIndex = callIndex;
        }

        internal CilMethodBody Body => _stack.Body;

        /// <summary>Gets the handler that the rewrite turns into a builder.</summary>
        internal CilLocalVariable Handler { get; }

        internal CilLocalVariable? Provider { get; }

        /// <summary>Gets the index of the instruction loading the handler's address.</summary>
        internal int ReceiverIndex { get; }

        internal int CallIndex { get; }

        internal CilInstructionCollection Instructions => Body.Instructions;

        /// <summary>Returns the instruction that pushed the call's argument a number of places below the top.</summary>
        internal CilInstruction? Argument(int depth)
        {
            return _stack.Find(Instructions[CallIndex], depth);
        }

        /// <summary>
        ///     Creates an instruction that pushes the provider or a null reference where the handler has none.
        /// </summary>
        internal CilInstruction LoadProvider()
        {
            return Provider is null
                ? new CilInstruction(CilOpCodes.Ldnull)
                : new CilInstruction(CilOpCodes.Ldloc, Provider);
        }

        internal void Append(MemberReference append, IEnumerable<CilInstruction> text)
        {
            List<CilInstruction> replacing =
            [
                .. text,
                new CilInstruction(CilOpCodes.Callvirt, append),
                new CilInstruction(CilOpCodes.Pop)
            ];

            // The call instruction is reused as the first replacement. A conditional hole's arm may branch to it and
            // must still reach the text.
            Instructions[CallIndex].Become(replacing[0].OpCode, replacing[0].Operand);
            Instructions.InsertRange(CallIndex + 1, replacing.Skip(1));
            Instructions[ReceiverIndex].Become(CilOpCodes.Ldloc, Handler);
        }
    }

    private sealed class FormattedHole
    {
        /// <summary>
        ///     Gets the width to pad to. A positive one pads on the left and a negative one on the right.
        /// </summary>
        internal required int Alignment { get; init; }

        /// <summary>Gets the format the value is written in. It is <c>null</c> for the default text.</summary>
        internal required string? Format { get; init; }

        /// <summary>Gets the index of the first instruction pushing the alignment or the format.</summary>
        internal required int First { get; init; }
    }

    private sealed class StringBuilderReferences
    {
        private readonly Dictionary<TypeSignature, MemberReference> _appends = new(SignatureComparer.Default);
        private readonly Dictionary<TypeSignature, MemberReference> _texts = new(SignatureComparer.Default);
        private readonly ModuleDefinition _module;
        private readonly TypeSignature _provider;

        internal StringBuilderReferences(ModuleDefinition module)
        {
            _module = module;
            BuilderType = new TypeReference(
                    module, module.CorLibTypeFactory.CorLibScope, "System.Text", "StringBuilder")
                .ToTypeSignature(false);

            Construct = new MemberReference(BuilderType.ToTypeDefOrRef(), ".ctor",
                MethodSignature.CreateInstance(module.CorLibTypeFactory.Void, [module.CorLibTypeFactory.Int32]));

            ToStringOf = new MemberReference(BuilderType.ToTypeDefOrRef(), "ToString",
                MethodSignature.CreateInstance(module.CorLibTypeFactory.String));

            ObjectToString = new MemberReference(module.CorLibTypeFactory.Object.Type, "ToString",
                MethodSignature.CreateInstance(module.CorLibTypeFactory.String));

            var text = module.CorLibTypeFactory.String;
            ObjectText = new MemberReference(text.Type, "Concat",
                MethodSignature.CreateStatic(text, [module.CorLibTypeFactory.Object]));
            PadLeft = new MemberReference(text.Type, "PadLeft",
                MethodSignature.CreateInstance(text, [module.CorLibTypeFactory.Int32]));
            PadRight = new MemberReference(text.Type, "PadRight",
                MethodSignature.CreateInstance(text, [module.CorLibTypeFactory.Int32]));
            _provider = new TypeReference(module, module.CorLibTypeFactory.CorLibScope, "System", "IFormatProvider")
                .ToTypeSignature(false);
            FormatOne = new MemberReference(text.Type, "Format",
                MethodSignature.CreateStatic(text, [_provider, text, module.CorLibTypeFactory.Object]));
            EnumText = new MemberReference(
                new TypeReference(module, module.CorLibTypeFactory.CorLibScope, "System", "Enum"), "ToString",
                MethodSignature.CreateInstance(text, [text]));
        }

        internal TypeSignature BuilderType { get; }

        internal MemberReference Construct { get; }

        internal MemberReference ToStringOf { get; }

        /// <summary>Gets <c>System.Object</c>'s text method for constrained calls.</summary>
        internal MemberReference ObjectToString { get; }

        /// <summary>
        ///     Gets the method that returns an object's text. It returns the empty string for <c>null</c>.
        /// </summary>
        internal MemberReference ObjectText { get; }

        internal MemberReference FormatOne { get; }

        internal MemberReference EnumText { get; }

        internal MemberReference PadLeft { get; }

        internal MemberReference PadRight { get; }

        internal TypeSignature StringType => _module.CorLibTypeFactory.String;

        internal TypeSignature ObjectType => _module.CorLibTypeFactory.Object;

        internal MemberReference? Append(ITypeDescriptor type)
        {
            if (Parameter(type) is not { } parameter) return null;
            if (_appends.TryGetValue(parameter, out var existing)) return existing;

            var append = new MemberReference(BuilderType.ToTypeDefOrRef(), "Append",
                MethodSignature.CreateInstance(BuilderType, [parameter]));

            _appends[parameter] = append;
            return append;
        }

        /// <summary>
        ///     Gets the method a value of an external type formats itself with. Returns <c>null</c> if it has none.
        /// </summary>
        internal MemberReference? TextOf(TypeSignature value)
        {
            if (_texts.TryGetValue(value, out var existing)) return existing;
            if (ReadsFormat(value) is not { } readsFormat) return null;

            var text = _module.CorLibTypeFactory.String;
            var signature = readsFormat
                ? MethodSignature.CreateInstance(text, [text, _provider])
                : MethodSignature.CreateInstance(text);
            var method = new MemberReference(value.ToTypeDefOrRef(), "ToString", signature);

            _texts[value] = method;
            return method;
        }

        // A type that is not formattable ignores the format like the handler does.
        private static bool? ReadsFormat(TypeSignature value)
        {
            if (CorLibScalars.Of(value) is { } scalar) return scalar.IsNative ? null : scalar.IsNumber;
            if (value.IsTypeOf("System", "Decimal")) return true;
            if (!HostValueLocals.IsHostSlotType(value) || value.GetUnderlyingTypeDefOrRef() is not { } named)
                return null;

            if (named.ResolveDefinition() is not { IsByRefLike: false } definition) return null;
            if (definition.Methods.Any(IsFormattingToString)) return true;

            return IsFormattable(definition) ? null : false;
        }

        private TypeSignature? Parameter(ITypeDescriptor type)
        {
            if (_module.CorLibTypeFactory.FromType(type) is { } corlib)
                return corlib.ElementType is ElementType.String or ElementType.Object
                       || CorLibScalars.Of(corlib.ElementType) is { IsNative: false }
                    ? corlib
                    : null;

            return type.IsTypeOf("System", "Decimal")
                ? new TypeReference(_module, _module.CorLibTypeFactory.CorLibScope, "System", "Decimal")
                    .ToTypeSignature(true)
                : null;
        }
    }
}
