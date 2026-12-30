using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Collections;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Compile;
using CyutieVM.Core.Compile.Calls;
using CyutieVM.Core.Compile.ExceptionHandling;
using CyutieVM.Core.Compile.Inlining;
using CyutieVM.Core.Compile.Layout;
using CyutieVM.Core.Crypto.Watermark;
using CyutieVM.Core.EGraph;
using CyutieVM.Core.Front.Analysis;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Front.ControlFlow;
using CyutieVM.Core.Front.Generics;
using CyutieVM.Core.Front.Metadata;
using CyutieVM.Core.Front.Reflection;
using CyutieVM.Core.Front.Ssa;
using CyutieVM.Core.Front.Structs;
using CyutieVM.Core.Passes.Analyses;
using CyutieVM.Core.Select.Lowering.Rules;
using CyutieVM.Core.Values;
using Echo.Ast;
using Echo.Code;

namespace CyutieVM.Core.Select.Lowering;

internal sealed partial class BlockLowerer
{
    private readonly LoweringRuleRegistry _registry;

    private readonly Dictionary<IVariable, ArrayLiteralTemp> _arrayLiterals = [];

    private readonly Block _block;

    private readonly CompileContext _compile;

    private readonly Dictionary<EClassId, int> _concreteType = [];

    private readonly HashSet<EClassId> _typedArrays = [];

    private readonly HashSet<EClassId> _notDelegates = [];

    private readonly HashSet<EClassId> _mayBeNull = [];

    private readonly Func<int, IMethodDescriptor, int?>? _interfaceImplementationOf;

    private readonly CallResultType? _resultTypeOf;

    private readonly Func<FieldDefinition, int?>? _concreteFieldOf;

    private readonly IDictionary<SsaValue, int>? _concreteTypes;

    private readonly SsaFacts<ValueNature>? _provenValues;

    private readonly IReadOnlyDictionary<int, int>? _localTypes;

    private readonly ILoweringContext _context;

    private readonly IStatementScope _scope;

    private readonly ConventionPlan? _conventions;

    private readonly LiftCore _core;

    private readonly Dictionary<SsaVariable, EClassId> _current = [];

    private readonly ConvertedDiamond? _diamond;

    private readonly HashSet<EClassId> _exceptionObjects = [];

    private readonly ExceptionTypeTable? _exceptionTypes;

    private readonly HashSet<IVariable> _exceptionVars = [];

    private readonly Dictionary<IVariable, FieldAlias> _fieldAddressAliases = [];

    private readonly int[] _flatArgLayout;

    private readonly Dictionary<EClassId, PendingHostArray> _hostArrays = [];

    private readonly Dictionary<CilLocalVariable, PendingHostArray> _inlineBuffers = [];

    private readonly InlinePolicy? _inlinePolicy;

    private readonly ICollection<CilInstruction>? _inlinedSites;

    private readonly Dictionary<SsaValue, EClassId> _inputs = [];

    private readonly Func<IMethodDescriptor, int?>? _internalCallee;

    private readonly IReadOnlySet<MethodDefinition> _placedAtALevel = new HashSet<MethodDefinition>();

    private readonly MethodDefinition? _secretUnlock;

    private readonly IReadOnlyDictionary<object, int>? _memoryBackedSlotOffsets;

    private readonly IReadOnlySet<SsaVariable> _memoryVars;

    private readonly IReadOnlySet<MethodDefinition> _hostEnteredMethods;

    private readonly MethodDefinition? _method;

    private readonly Dictionary<EClassId, IMethodDescriptor> _methodAddressOf = [];

    private readonly int _methodProgramIndex;

    private readonly IReadOnlyDictionary<TypeDefinition, TypeShape> _objectShapes;

    private readonly Func<IMethodDescriptor, IMethodDescriptor>? _resolveGenericCallee;

    private readonly Dictionary<SsaValue, EClassId> _resolved = [];

    private readonly Dictionary<SsaValue, EClassId> _versions = [];

    private readonly IReadOnlyDictionary<CilInstruction, int>? _returnBufferOffsets;

    private readonly HashSet<CilInstruction> _seen = [];

    private readonly KeySchedule? _selectionKeys;

    private readonly SpecializedTypes _specializedTypes;

    private readonly SsaContext _ssa;

    private readonly Dictionary<IVariable, (EClassId Id, Width Width)> _stackTemps = [];

    private readonly Dictionary<IVariable, (TypeDefinition Type, EClassId[] Leaves)> _stackStructs = [];

    private readonly Dictionary<(object Receiver, string Field), EClassId> _structFields = [];

    private readonly IReadOnlyList<(int BaseOffset, int FieldOffset, int FlatArgIndex)>? _structParamPrologueWrites;

    private readonly StructShapeResolver _structShapes;

    private CompareBranch? _compareBranch;

    private InstructionExpression<CilInstruction>? _hostArrayCallSite;

    private int _inlineBudgetRemaining = InlinePolicy.MaxInlineCallerGrowth;

    private CilInstruction? _lastInstruction;

    private int _nextInputIndex;

    private long? _raiseMask;

    private EClassId? _raiseMaskValue;

    private string? _raiseType;

    private EClassId? _raiseValue;

    private bool _raises;

    private bool _rethrows;

    private EClassId? _switchIndex;

    private EClassId? _returnValue;

    private int _selectionOrdinal;

    private IReadOnlyDictionary<IVariable, int> _slotReads = new Dictionary<IVariable, int>();

    private TailTransfer? _tailTransfer;

    private BlockLowerer(
        Block block,
        SsaContext ssa,
        EGraph.EGraph graph,
        CompileContext context,
        IReadOnlyList<(int BaseOffset, int FieldOffset, int FlatArgIndex)>? structParamPrologueWrites)
    {
        _block = block;
        _ssa = ssa;
        _diamond = ssa.ConvertedDiamondAt(block);
        _compile = context;
        _registry = context.Rules;
        _selectionKeys = context.SelectionKeys;
        _methodProgramIndex = context.MethodProgramIndex;
        _exceptionTypes = context.ExceptionTypes;
        _objectShapes = context.ObjectShapes;
        _specializedTypes = context.SpecializedTypes;
        _internalCallee = context.InternalCallee;
        _secretUnlock = context.SecretUnlock;
        _outboundInternalCallees = context.OutboundInternalCallees;
        _placedAtALevel = context.LeveledMethods;
        _conventions = context.Conventions;
        _interfaceImplementationOf = context.InterfaceImplementationOf;
        _resultTypeOf = context.ResultTypeOf;
        _concreteFieldOf = context.ConcreteFieldOf;
        _resolveGenericCallee = context.ResolveGenericCallee;
        _inlinePolicy = context.InlinePolicy;
        _inlinedSites = context.InlinedSites;
        _memoryVars = context.MemoryVars ?? new HashSet<SsaVariable>();
        _hostEnteredMethods = context.HostEnteredMethods;
        _method = context.Method;
        _returnBufferOffsets = context.ReturnBufferOffsets;
        _memoryBackedSlotOffsets = context.MemoryBackedSlotOffsets;
        _structParamPrologueWrites = structParamPrologueWrites;
        _core = NewCore(graph, context, context.DisableChecks, context.Convention);
        _metadata = new MetadataBoundLowering(_core, _method, Unsupported);
        _referenceKinds = context.ReferenceKinds;
        _concreteTypes = context.ConcreteTypes;
        _provenValues = context.ProvenValues;
        _localTypes = context.LocalTypes;
        _context = new Context(this);
        _scope = new Scope(this);
        _structShapes = new StructShapeResolver(Unsupported);

        var argumentCount = _method is { } m ? m.Parameters.Count + (m.IsStatic ? 0 : 1) : 0;
        _flatArgLayout = MetadataFacts.FlatArgumentLayout(argumentCount, ArgFieldCount);
    }

    private IMethodDescriptor ResolveCallee(IMethodDescriptor descriptor)
    {
        return _resolveGenericCallee is { } resolve ? resolve(descriptor) : descriptor;
    }

    public static BlockCode Lower(
        Block block,
        SsaContext ssa,
        CompileContext? context = null,
        IReadOnlyList<(int BaseOffset, int FieldOffset, int FlatArgIndex)>? structParamPrologueWrites = null)
    {
        var graph = new EGraph.EGraph();
        var lowerer = new BlockLowerer(
            block, ssa, graph, context ?? CompileContext.Empty, structParamPrologueWrites);
        return lowerer.Run();
    }

    private bool Dissolving => !_registry.Handles(CilCode.Call);

    private BlockCode Run()
    {
        _core.InitEffect();

        // Each memory-backed struct parameter's region must be filled from its arguments before the block's statements
        // run.
        if (_structParamPrologueWrites is { Count: > 0 } prologueWrites)
            foreach (var (baseOffset, fieldOffset, flatArgIndex) in prologueWrites)
                _core.EmitStoreInd(_core.FrameAddrNode(baseOffset), _core.EmitParam(flatArgIndex), fieldOffset);

        _slotReads = HostArrayArgument.CountReads(_block.Statements);
        FindInlineBuffers();

        foreach (var stmt in _block.Statements)
            Exec(stmt);

        return new BlockCode
        {
            Graph = _core.Graph,
            Block = _block,
            Inputs = _inputs,
            Outputs = ComputeOutputs(),
            ReturnValue = _returnValue,
            Effect = _core.Effect,
            InstructionTable = _core.InstructionTable,
            Provenance = _core.Provenance,
            CompareBranch = _compareBranch,
            Raises = _raises,
            RaiseMask = _raiseMask,
            RaiseMaskValue = _raiseMaskValue,
            RaiseType = _raiseType,
            Rethrows = _rethrows,
            SwitchIndex = _switchIndex,
            RaiseValue = _raiseValue,
            TailTransfer = _tailTransfer,
            ConstantDifferences = ComparisonVariance.FindConstantComparisons(_core.Graph)
        };
    }

    private ReadOnlySpan<byte> SelectionKey()
    {
        if (_selectionKeys is not { } keys) return default;
        return keys.SelectionVarietyKey(new SiteId(_methodProgramIndex, _selectionOrdinal++));
    }

    private (EClassId Id, Width Width)? LowerThroughRegistry(CilInstruction ins, EClassId[] args, Width[] argWidths)
    {
        var rule = _registry.Rule(ins.OpCode.Code, SelectionKey())
                   ?? throw Unsupported(ins, $"No lowering rule claims {ins.OpCode.Code}.");
        return rule.Lower(_context, ins, args, argWidths);
    }

    private (EClassId Id, Width Width)? TailPrefixed(CilInstruction prefix)
    {
        var il = _method?.CilMethodBody?.Instructions;
        var at = il?.IndexOf(prefix) ?? -1;
        if (at >= 0 && at + 1 < il!.Count && il[at + 1].OpCode.Code is CilCode.Calli)
            throw Unsupported(prefix, "A tail call through a function pointer has no method a recursion through it "
                                      + "could run in one frame of.");

        return null;
    }

    private bool IsAddress(Expression<CilInstruction> value)
    {
        if (value is not InstructionExpression<CilInstruction> { Instruction: var producer } produced) return false;

        return producer.OpCode.Code switch
        {
            CilCode.Ldflda or CilCode.Ldsflda or CilCode.Ldloca or CilCode.Ldloca_S or CilCode.Ldarga
                or CilCode.Ldarga_S or CilCode.Ldelema => true,
            CilCode.Conv_I or CilCode.Conv_U or CilCode.Conv_I8 or CilCode.Conv_U8 or CilCode.Conv_Ovf_I
                or CilCode.Conv_Ovf_U or CilCode.Conv_Ovf_I_Un or CilCode.Conv_Ovf_U_Un => produced.Arguments.Any(IsAddress),
            _ => _method?.CilMethodBody is { } body
                 && StackProducers.TypeOf(producer, body) is ByReferenceTypeSignature or PointerTypeSignature
        };
    }

    private UnsupportedIlException Unsupported(CilInstruction? instruction, string reason)
    {
        return new UnsupportedIlException(instruction ?? _lastInstruction, reason) { Method = _method };
    }

    private ExternalCallInfo ResolveExternalCall(IMethodDescriptor descriptor, CilInstruction? ins)
    {
        return Classified(_metadata.ResolveExternalCall(descriptor, ins, _outboundInternalCallees), descriptor, ins);
    }

    private ExternalCallInfo ResolveExternalCall(
        IMethodDescriptor descriptor, CilInstruction? ins, HostHolderOperands held)
    {
        return Classified(
            held.IsEmpty
                ? _metadata.ResolveExternalCall(descriptor, ins, _outboundInternalCallees)
                : _metadata.ResolveExternalCall(descriptor, ins, _outboundInternalCallees, held),
            descriptor, ins);
    }

    private ExternalCallInfo Classified(ExternalCallInfo info, IMethodDescriptor descriptor, CilInstruction? ins)
    {
        info = info with { WithoutProgramObjects = OperandsWithoutProgramObjects(info, descriptor, ins) };

        return _placedAtALevel.Count > 0
               && OwnDefinitions.FindMethod(descriptor) is { } placed
               && _placedAtALevel.Contains(placed)
            ? info with { HostCall = HostCallKind.Level }
            : info;
    }

    // Use these facts only for the instruction's own call. A call that a lowering builds has other operands.
    private HashSet<int> OperandsWithoutProgramObjects(
        ExternalCallInfo info, IMethodDescriptor descriptor, CilInstruction? ins)
    {
        HashSet<int> without = [];
        if (ins is not { OpCode.Code: CilCode.Call or CilCode.Callvirt, Operand: IMethodDescriptor called }
            || !ReferenceEquals(called, descriptor))
            return without;

        const ObjectKinds program = ObjectKinds.Own | ObjectKinds.Boxed | ObjectKinds.Delegate;
        for (var operand = 0; operand < info.ArgCount; operand++)
            if (ReachOf(ins, info.ArgCount - 1 - operand) is { } reached && (reached.Kinds & program) == 0)
                without.Add(operand);

        return without;
    }

    private void MarkReceiverSeen(Expression<CilInstruction> receiver)
    {
        if (receiver is not InstructionExpression<CilInstruction> receiverExpr) return;
        _seen.Add(receiverExpr.Instruction);
        if (receiverExpr.Instruction.OpCode.Code is CilCode.Ldflda or CilCode.Ldfld
            && receiverExpr.Arguments.Count == 1)
            MarkReceiverSeen(receiverExpr.Arguments[0]);
    }

    private void Exec(Statement<CilInstruction> stmt)
    {
        switch (stmt)
        {
            case ExpressionStatement<CilInstruction>
            {
                Expression: InstructionExpression<CilInstruction> chosen
            } when _diamond?.SelectedBy(chosen.Instruction) is { } selected:
                LowerSelect(selected, chosen);
                break;

            case ExpressionStatement<CilInstruction> expressionStatement:
                if (expressionStatement.Expression is InstructionExpression<CilInstruction> branch)
                {
                    if (CompareBranchSelector(branch.Instruction.OpCode.Code) is { } compareBranch)
                    {
                        // Constant propagation has removed the other way and there is nothing left to decide.
                        if (_block.Successors.Count == 1)
                        {
                            foreach (var argument in branch.Arguments) EvalForEffect(argument);
                            break;
                        }

                        LowerCompareBranch(branch, compareBranch.Selector, compareBranch.TakenWhenCompareHolds, compareBranch.Unsigned);
                        break;
                    }

                    if (branch.Instruction.OpCode.Code is CilCode.Brtrue or CilCode.Brfalse
                        && NeedsBlockLoweredCondition(branch))
                    {
                        LowerValueBranch(branch);
                        break;
                    }

                    // The machine reads a switch index from a home the method keeps and refuses one computed inline.
                    if (!Dissolving && branch.Instruction.OpCode.Code == CilCode.Switch
                        && branch.Arguments.Count == 1)
                    {
                        _switchIndex = Eval(branch.Arguments[0]).Id;
                        break;
                    }

                    if (IsControlFlow(branch.Instruction))
                        break;
                }

                if (expressionStatement.Expression is InstructionExpression<CilInstruction> raise
                    && raise.Instruction.OpCode.Code is CilCode.Throw or CilCode.Rethrow)
                {
                    LowerRaise(raise);
                    break;
                }

                if (IsExceptionPop(expressionStatement.Expression))
                    break;
                EvalForEffect(expressionStatement.Expression);
                break;

            // A phi with no sources in a block with no predecessor is the exception at a handler's entry.
            case PhiStatement<CilInstruction> { Sources.Count: 0 } stackPhi:
                if (_block.Predecessors.Count == 0) _exceptionVars.Add(stackPhi.Representative);
                break;

            case PhiStatement<CilInstruction>:
                throw Unsupported(null,
                    "Echo's own diamond-merge phi inside a per-block e-graph is outside this walker's straight-line "
                    + "scope.");

            // A compound field assignment such as p.X += 100 dups the field address. Every variable Echo binds aliases
            // that address and not a value.
            case AssignmentStatement<CilInstruction> aliasAssignment
                when AstInterceptions.TryBindFieldAlias(_scope, aliasAssignment, out var aliasBound):
            {
                if (!aliasBound)
                    throw Unsupported(null,
                        "A dup'd field-address assignment naming an unresolvable/nested field is not supported.");

                break;
            }

            // Echo presents csc's dup of a newarr as one assignment to both stack slots. This adds the binding that the
            // InitializeArray interception reads.
            case AssignmentStatement<CilInstruction> literalAssignment
                when RvaFieldInit.TryArrayLiteralDup(literalAssignment.Expression, out var literalNewarr):
            {
                var (literalArray, literalWidth) = Eval(literalNewarr!);
                foreach (var variable in literalAssignment.Variables)
                {
                    _arrayLiterals[variable] = new ArrayLiteralTemp(literalArray, literalWidth, literalNewarr!);
                }

                OpenHostArray(literalAssignment, literalArray);
                break;
            }

            case AssignmentStatement<CilInstruction> bound:
            {
                if (Dissolving
                    && bound.Variables.Count == 1
                    && bound.Expression is InstructionExpression<CilInstruction> pushed
                    && StackStructTypeOf(bound.Expression) is { } stackStruct)
                {
                    var pushedLeaves = StructLeaves(bound.Expression, stackStruct, pushed.Instruction);
                    _stackStructs[bound.Variables[0]] = (stackStruct, pushedLeaves);

                    break;
                }

                var value = Eval(bound.Expression);
                ExtendHostArray(bound, value.Id);
                foreach (var variable in bound.Variables)
                {
                    _stackTemps[variable] = value;
                }

                break;
            }

            default:
                throw Unsupported(null,
                    $"AST statement {stmt.GetType().Name} is outside the per-block e-graph's straight-line subset.");
        }
    }

    private static bool IsControlFlow(CilInstruction ins)
    {
            // leave is skipped like br. The CFG codegen emits endfinally as the return from the finally subroutine.
        return ins.OpCode.Code is CilCode.Br or CilCode.Brtrue or CilCode.Brfalse or CilCode.Switch
            or CilCode.Leave or CilCode.Leave_S or CilCode.Endfinally;
    }

    private bool IsExceptionPop(Expression<CilInstruction> expr)
    {
        return expr is InstructionExpression<CilInstruction>
               {
                   Instruction.OpCode.Code: CilCode.Pop, Arguments: [VariableExpression<CilInstruction> v]
               }
               && _exceptionVars.Contains(v.Variable);
    }

    // The program's type for a value still applies after a later conversion to object.
    private (EClassId Id, Width Width) Typed(CilInstruction producer, (EClassId Id, Width Width) value)
    {
        if (_method?.CilMethodBody is not { } body) return value;

        var type = StackProducers.TypeOf(producer, body);
        if (type is SzArrayTypeSignature) _typedArrays.Add(value.Id);
        if (DelegatesAsObjects.CannotBeOne(type)) _notDelegates.Add(value.Id);

        return value;
    }

    private bool IsEngineArray(EClassId value)
    {
        return _typedArrays.Contains(value) && _core.ReferenceKinds.Of(value) != ReferenceKind.Handle;
    }

    private (EClassId Id, Width Width) Eval(Expression<CilInstruction> expr)
    {
        return expr switch
        {
            InstructionExpression<CilInstruction> instructionExpr =>
                Typed(instructionExpr.Instruction, EvalInstruction(instructionExpr)
                    ?? throw Unsupported(instructionExpr.Instruction,
                        $"{instructionExpr.Instruction.OpCode.Code} produced no value but was used where one is "
                        + "required.")),

            VariableExpression<CilInstruction> literalVariableExpr
                when _arrayLiterals.TryGetValue(literalVariableExpr.Variable, out var literalTemp) =>
                (literalTemp.Array, literalTemp.Width),

            VariableExpression<CilInstruction> temporaryExpr
                when _stackTemps.TryGetValue(temporaryExpr.Variable, out var temporary) => temporary,

            VariableExpression<CilInstruction> exceptionExpr
                when _exceptionVars.Contains(exceptionExpr.Variable) => ReadExceptionObject(),

            VariableExpression<CilInstruction> carried => throw Unsupported(null,
                $"The value {carried.Variable.Name} that the evaluation stack passes into this block is outside this "
                + "driver's CIL-derived SSA model."),

            _ => throw Unsupported(null,
                $"AST expression {Describe(expr)} is outside the per-block e-graph's straight-line subset.")
        };
    }

    private static string? FrameworkStructRefusal(CilInstruction ins)
    {
        if (ins.OpCode.Code is not (CilCode.Call or CilCode.Callvirt or CilCode.Newobj)
            || ins.Operand is not IMethodDescriptor { DeclaringType: TypeSpecification { Signature: GenericInstanceTypeSignature generic } })
            return null;

        foreach (var argument in generic.TypeArguments)
            if (StructFieldAccess.StructTypeOf(argument) is { } declared)
                return $"A framework member of '{generic.FullName}' holds the host's own copy of the struct "
                       + $"'{declared.FullName}' this module declares. The host has no type to hold it as because this "
                       + "compiler dissolves every type of the program and ships none readable. The method stays CLR "
                       + "code.";

        return null;
    }

    private static string Describe(Expression<CilInstruction> expr)
    {
        return expr switch
        {
            InstructionExpression<CilInstruction> instruction => $"`{instruction.Instruction.OpCode.Code}`",
            VariableExpression<CilInstruction> variable => $"a read of {variable.Variable.Name}",
            _ => expr.GetType().Name
        };
    }

    private void EvalForEffect(Expression<CilInstruction> expr)
    {
        switch (expr)
        {
            case InstructionExpression<CilInstruction> instructionExpr:
                EvalInstruction(instructionExpr);
                break;
            default:
                throw Unsupported(null,
                    $"AST expression {expr.GetType().Name} is outside the per-block e-graph's straight-line subset.");
        }
    }

    private (EClassId Id, Width Width)? EvalInstruction(InstructionExpression<CilInstruction> e)
    {
        var ins = e.Instruction;
        _lastInstruction = ins;
        _seen.Add(ins);

        if (TryLowerHeldCopy(e, ins) is { } copied) return copied;

            // Folded before the operands are evaluated because a params buffer's storage will not exist.
        if (Dissolving)
        {
            if (TryLowerInlineArrayIdiom(e, ins, out var inlineArrayResult))
                return inlineArrayResult;

            if (TryLowerScalarizedStructAccess(e, ins, out var scalarizedResult))
                return scalarizedResult;

            if (TryLowerReflectionIdiom(e, ins, out var reflectionResult))
                return reflectionResult;

            if (TryLowerStructComposition(e, ins, out var compositionResult))
                return compositionResult;
        }

        EClassId[] args;
        Width[] argWidths;
        try
        {
            EvalArguments(e, ins, out args, out argWidths);
        }
        catch (UnsupportedIlException refused) when (FrameworkStructRefusal(ins) is { } why)
        {
            throw Unsupported(ins, $"{why} Its arguments were refused as: {refused.Message}");
        }

        NoteHostArraySite(e, args);

        WidthInference.RefuseFloatOperandOnIntegerOp(ins, argWidths, Unsupported);

        if (ins.OpCode.Code is CilCode.Add or CilCode.Sub or CilCode.Add_Ovf or CilCode.Add_Ovf_Un or CilCode.Sub_Ovf
                or CilCode.Sub_Ovf_Un
            && e.Arguments.Any(IsAddress))
            throw Unsupported(ins, "An address is offset or subtracted here. An address of this machine counts cells "
                                   + "where the CLR's counts bytes.");

        return ins.OpCode.Code switch
        {
            CilCode.Nop => null,
            CilCode.Pop => null,

            CilCode.Break => null,

            // These prefixes need no code. Unaligned access cannot be observed with cells and every access is already
            // its own load or store in order.
            CilCode.Readonly or CilCode.Unaligned or CilCode.Volatile => null,

            // A recursion into the same method is already a loop by now. Any other tail call is lowered as a call
            // followed by a return.
            CilCode.Tailcall => TailPrefixed(ins),

            CilCode.Ckfinite => (_core.EmitCheckFinite(args[0]), argWidths[0]),

            CilCode.Constrained => LowerConstrainedPrefix(ins),

            CilCode.Mkrefany => (LowerMkRefAny(ins, args), Width.Int64),
            CilCode.Refanyval => (LowerRefAnyVal(ins, args), Width.Int64),

            // A typed reference gives the same token as typeof and a comparison between them agrees.
            CilCode.Refanytype => (_core.EmitRefAnyType(args[0]), Width.Int64),

            CilCode.Ceq or CilCode.Clt or CilCode.Cgt or CilCode.Clt_Un or CilCode.Cgt_Un
                when FloatComparison.Compare(ins.OpCode.Code) is { } floatCompare
                     && (argWidths[0].IsFloatingPoint() || argWidths[1].IsFloatingPoint()) =>
                (FloatComparison.Lower(_core, floatCompare, args[0], args[1]), Width.Int32),

            CilCode.Ceq => (_core.EmitCompare(CmpKind.Equal, false, args[0], args[1]), Width.Int32),
            CilCode.Clt => (_core.EmitCompare(CmpKind.Less, false, args[0], args[1]), Width.Int32),
            CilCode.Cgt => (_core.EmitCompare(CmpKind.Greater, false, args[0], args[1]), Width.Int32),
            CilCode.Clt_Un => (_core.EmitCompare(CmpKind.Less, true, args[0], args[1]), Width.Int32),
            CilCode.Cgt_Un => (_core.EmitCompare(CmpKind.Greater, true, args[0], args[1]), Width.Int32),

            CilCode.Ret => (LowerRet(args, argWidths), Width.Int64),

            CilCode.Endfilter => (LowerEndFilter(args), Width.Int64),

            CilCode.Newobj when _registry.Handles(CilCode.Newobj) =>
                LowerThroughRegistry(ins, args, argWidths),
            CilCode.Newobj => (LowerNewObj(ins, args), Width.Int64),
            CilCode.Ldloca or CilCode.Ldloca_S when !Dissolving =>
                (_core.EmitStored(ins, [], LocalOperand(ins).VariableType.MakeByReferenceType()),
                    Width.Int64),
            CilCode.Ldarga or CilCode.Ldarga_S when !Dissolving =>
                (_core.EmitStored(ins, [], ParameterOperand(ins).ParameterType.MakeByReferenceType()),
                    Width.Int64),
            CilCode.Ldloca or CilCode.Ldloca_S =>
                (MemoryBackedPointer(LocalOperand(ins)) ?? throw Unsupported(ins,
                        $"Taking the address of a local of type '{LocalOperand(ins).VariableType.FullName}' is only "
                        + $"supported for a slot the frame layout gave a region."),
                    Width.Int64),
            CilCode.Ldarga or CilCode.Ldarga_S =>
                (MemoryBackedPointer(ParameterOperand(ins)) ?? throw Unsupported(ins,
                        $"Taking the address of a parameter of type '{ParameterOperand(ins).ParameterType.FullName}' "
                        + $"is only supported for a slot the frame layout gave a region."),
                    Width.Int64),
            // The dissolving rule set claims no calls. The set that keeps the body claims them because a body written
            // back needs its calls.
            CilCode.Call when _registry.Handles(CilCode.Call) =>
                LowerThroughRegistry(ins, args, argWidths),
            // A kept callvirt would drop the prefix that decides what its receiver is.
            CilCode.Callvirt when ConstrainedTypeOf(ins) is null && _registry.Handles(CilCode.Callvirt) =>
                LowerThroughRegistry(ins, args, argWidths),

            CilCode.Call when ConstrainedTypeOf(ins) is { } constrained
                              && ins.Operand is IMethodDescriptor { Signature.HasThis: false } => throw Unsupported(ins,
                "A static member an interface declares is not supported when reached through a constrained call on "
                + $"'{constrained.FullName}'."),
            CilCode.Call => (LowerCall(ins, args, argWidths), CallReturnWidth(ins)),
            CilCode.Callvirt => (LowerCallVirt(ins, args, argWidths), CallReturnWidth(ins)),

            CilCode.Jmp => LowerJmp(ins),

            // The size comes from the host because programs compare it with what .NET returns.
            CilCode.Sizeof =>
                (_metadata.LowerSizeOf(ins), Width.Int32),

            CilCode.Ldftn => (LowerLdftn(ins), Width.Int64),
            CilCode.Ldvirtftn => (LowerLdvirtftn(ins, args), Width.Int64),
            CilCode.Calli => (LowerCalli(ins, args, argWidths), AstInterceptions.CalliReturnWidth(ins)),

            // The registry rules define the supported opcodes. An unclaimed opcode makes the method fall back to a
            // renamed CLR body.
            _ => _registry.Handles(ins.OpCode.Code)
                ? LowerThroughRegistry(ins, args, argWidths)
                : throw Unsupported(ins,
                    $"CIL opcode {ins.OpCode.Code} is outside the per-block e-graph's supported subset.")
        };
    }

    private static Width UseWidth(CilInstruction ins)
    {
        return ins.Operand switch
        {
            CilLocalVariable local => WidthInference.WidthOf(local.VariableType),
            Parameter parameter => WidthInference.WidthOf(parameter.ParameterType),
            _ => Width.Int64
        };
    }

    private EClassId LowerRet(EClassId[] args, Width[] argWidths)
    {
        var value = args.Length > 0 ? args[0] : _core.EmitConst(Value.I64(0));

        // A 64-bit value returned as int32 has to be made canonical again.
        if (args.Length > 0 && _method?.Signature is { } sig)
            value = CorLibScalars.Of(sig.ReturnType) is not { NarrowsOnStore: true }
                    && WidthInference.BoundaryTruncateSigned(sig.ReturnType, argWidths[0]) is { } signed
                ? _core.EmitTruncate(value, 32, signed)
                : _core.KeptAs(sig.ReturnType, value);
        _returnValue = value;
        return value;
    }

    private EClassId LowerEndFilter(EClassId[] args)
    {
        if (args.Length == 0)
            throw Unsupported(null, "An endfilter with no verdict on the stack is not supported.");

        // The runtime treats only one as true.
        _returnValue = _core.EmitCompare(CmpKind.Equal, false, args[0], _core.EmitConst(Value.I64(1)));

        return _returnValue.Value;
    }

    private (EClassId Id, Width Width) ReadExceptionObject()
    {
        var read = _core.EmitExceptionObject();
        _exceptionObjects.Add(read);
        return (read, Width.Int64);
    }

    private StructShape? StructShapeOf(TypeSignature type)
    {
        return _structShapes.StructShapeOf(type);
    }

    private StructShape StructShapeOfInstantiation(Instantiation instantiation)
    {
        return _structShapes.GetInstantiationShape(instantiation);
    }

    private int ArgFieldCount(int argIndex)
    {
        return MetadataFacts.ArgFieldCount(_method, argIndex, StructShapeOf);
    }

    private int GetFlatSlot(int signatureIndex)
    {
        var physical = _method is { IsStatic: false } ? signatureIndex + 1 : signatureIndex;

        return FlatArgumentSlots.Of(_flatArgLayout, physical);
    }

    private EClassId RecordKindOfParameter(int signatureIndex, EClassId read)
    {
        if (_method is not { } method) return read;

        // A receiver has no signature index. An instance method of a laid out type runs on a dissolved object.
        if (signatureIndex < 0)
        {
            // The exact type is recorded with the kind because a host call that holds this object needs it. Both pass
            // through a block input together.
            if (ReceiverShape() is not null)
            {
                _core.ReferenceKinds.Record(read, ReferenceKind.Pointer);
                if (ExactReceiverShape() is { } shape) _concreteType[read] = shape.TypeId;
            }

            return read;
        }

        _core.ReferenceKinds.Record(read, ReferenceKindRule.OfParameter(method, signatureIndex, _hostEnteredMethods));

        return read;
    }

    private EClassId InitialParamFieldValue(Parameter param, StructShape shape, string dottedPath)
    {
        // The physical index counts the receiver and the signature index does not.
        var physicalIndex = _method is { IsStatic: false } ? param.Index + 1 : param.Index;
        return _metadata.InitialParamFieldValue(_flatArgLayout, physicalIndex, shape, dottedPath);
    }

    private StructShape StructShapeOfType(TypeDefinition typeDef)
    {
        return _structShapes.StructShapeOfType(typeDef);
    }

    private bool IsOneCellArrayElement(ITypeDefOrRef elementType)
    {
        return MetadataFacts.IsOneCellArrayElement(elementType, StructShapeOfType);
    }

    private int ArrayElementCells(ITypeDefOrRef elementType)
    {
        return MetadataFacts.ArrayElementCells(elementType, StructShapeOfType);
    }

    private bool IsFolded(CilInstruction ins)
    {
        return _metadata.IsFolded(ins);
    }

    private bool IsFolded(CilInstruction ins, out Value constant)
    {
        return _metadata.IsFolded(ins, out constant);
    }

    private int StaticOffset(CilInstruction ins)
    {
        return _metadata.StaticOffset(ins);
    }

    private int FieldOffset(CilInstruction ins)
    {
        return _metadata.FieldOffset(ins, _objectShapes, StructShapeOfType, StructShapeOfInstantiation,
            _specializedTypes);
    }

    private CilLocalVariable LocalOperand(CilInstruction ins)
    {
        return _metadata.LocalOperand(ins);
    }

    private Parameter ParameterOperand(CilInstruction ins)
    {
        return ins.Operand is Parameter parameter
            ? parameter
            : throw Unsupported(ins, "A parameter instruction with an unexpected operand is not supported.");
    }

    private EClassId LowerMkRefAny(CilInstruction ins, EClassId[] args)
    {
        if (args.Length != 1)
            throw Unsupported(ins, "A mkrefany takes exactly one pointer operand.");
        return _core.EmitMkRefAny(TypedReferenceTypeId(ins), args[0]);
    }

    private EClassId LowerRefAnyVal(CilInstruction ins, EClassId[] args)
    {
        if (args.Length != 1)
            throw Unsupported(ins, "A refanyval takes exactly one typed reference operand.");
        return _core.EmitRefAnyVal(TypedReferenceTypeId(ins), args[0]);
    }

    private int TypedReferenceTypeId(CilInstruction ins)
    {
        return ReflectionSiteLowering.TypeofTypeId(ins.Operand, _objectShapes)
               ?? throw Unsupported(ins,
                   "A typed reference over a type this compile cannot key is not supported.");
    }

    private EClassId? MemoryBackedPointer(object receiver)
    {
        if (receiver is Parameter param && StructFieldAccess.ByRefStructTypeOf(param.ParameterType) is not null)
            return _core.EmitParam(GetFlatSlot(param.Index));
        if (SlotOffset(receiver) is { } offset)
            return _core.FrameAddrNode(offset);

        // A null result tells the caller to scalarize. A union must not be scalarized because overlapping fields would
        // become independent slots. Every _structFields write here and in AstInterceptions happens only where
        // MemoryBackedPointer of that receiver is null.
        if (OverlappingDeclaredShape(receiver) is { } union)
            throw Unsupported(null,
                $"Receiver of overlapping (union) value type '{union}' has no memory-backed region in this block "
                + "lowering and a union has no scalarized form.");
        return null;
    }

    private TypeSignature? OverlappingDeclaredShape(object receiver)
    {
        var declared = receiver switch
        {
            CilLocalVariable local => local.VariableType,
            Parameter parameter => parameter.ParameterType,
            _ => null
        };
        if (declared is ByReferenceTypeSignature byRef) declared = byRef.BaseType;
        if (declared is null) return null;

        StructShape? shape;
        try
        {
            shape = StructShapeOf(declared);
        }
        catch (UnsupportedIlException)
        {
            return null;
        }

        return shape is { HasOverlappingFields: true } ? declared : null;
    }

    private EClassId LowerStructBox(CilInstruction ins, TypeDefinition boxTypeDef, object receiver)
    {
        var shape = StructShapeOfType(boxTypeDef);
        var ptr = MemoryBackedPointer(receiver);
        var fieldValues = new List<EClassId>();
        foreach (var leaf in StructFieldAccess.LeafFields(shape))
        {
            var value = ptr is { } p
                ? _core.EmitLoadInd(p, leaf.Offset)
                : _structFields.TryGetValue((receiver, leaf.Path), out var existing)
                    ? existing
                    : receiver is Parameter recvParam
                        ? InitialParamFieldValue(recvParam, shape, leaf.Path)
                        : throw Unsupported(ins,
                            $"Struct field {leaf.Path} has no definition in this block. A cross-block scalarized "
                            + $"struct box is not yet supported.");
            fieldValues.Add(value);
        }

        return _core.EmitBox(StructFieldAccess.BoxTypeId(boxTypeDef), fieldValues);
    }
}
