using System.Runtime.CompilerServices;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using Echo.Ast;
using Echo.Ast.Construction;
using Echo.Ast.Patterns;
using Echo.ControlFlow;
using Echo.Platforms.AsmResolver;

namespace CyutieVM.Core.Front.Cil.Patterns;

/// <summary>A method body analysed by Echo. Every rewrite shares it until one of them changes the body.</summary>
internal sealed class LiftedBody
{
    private static readonly ConditionalWeakTable<CilMethodBody, LiftedBody> Lifted = new();

    private readonly Fingerprint _fingerprint;
    private readonly Lazy<Trees> _trees;

    private LiftedBody(CilMethodBody body)
    {
        Body = body;
        Stack = StackProducers.For(body);
        _fingerprint = new Fingerprint(body);
        _trees = new Lazy<Trees>(() => new Trees(body), LazyThreadSafetyMode.ExecutionAndPublication);
    }

    public CilMethodBody Body { get; }

    public StackProducers Stack { get; }

    public IReadOnlyList<InstructionExpression<CilInstruction>> Expressions => _trees.Value.Expressions;

    public static LiftedBody Of(CilMethodBody body)
    {
        if (Lifted.TryGetValue(body, out var known) && known._fingerprint.Matches(body)) return known;

        // Echo finds instructions by offset and earlier rewrites may have left the offsets stale.
        body.Instructions.CalculateOffsets();
        var lifted = new LiftedBody(body);
        Lifted.AddOrUpdate(body, lifted);

        return lifted;
    }

    public InstructionExpression<CilInstruction>? ExpressionOf(CilInstruction instruction)
    {
        return _trees.Value.ExpressionOf(instruction);
    }

    /// <summary>
    ///     Returns a pattern matching the producing expression of a value that may be held in a variable.
    /// </summary>
    public Pattern<Expression<CilInstruction>> Made(Pattern<Expression<CilInstruction>> shape)
    {
        return new MadePattern(this, shape);
    }

    /// <summary>
    ///     Matches a shape against the expression that made the value <paramref name="depth" /> places below the top
    ///     before an instruction runs.
    /// </summary>
    public MatchResult Match(Pattern<Expression<CilInstruction>> shape, CilInstruction consumer, int depth)
    {
        return ExpressionOf(consumer) is { } taking && taking.Arguments.Count - 1 - depth is >= 0 and var index
            ? Made(shape).Match(taking.Arguments[index])
            : new MatchResult { IsSuccess = false };
    }

    private Expression<CilInstruction>? MadeBy(VariableExpression<CilInstruction> held)
    {
        if (held.Parent is not InstructionExpression<CilInstruction> taking) return null;

        var depth = taking.Arguments.Count - 1 - taking.Arguments.IndexOf(held);

        return Stack.Find(taking.Instruction, depth) is { } producer ? ExpressionOf(producer) : null;
    }

    private sealed class MadePattern : Pattern<Expression<CilInstruction>>
    {
        private readonly LiftedBody _body;
        private readonly Pattern<Expression<CilInstruction>> _shape;

        public MadePattern(LiftedBody body, Pattern<Expression<CilInstruction>> shape)
        {
            _body = body;
            _shape = shape;
        }

        protected override void MatchChildren(Expression<CilInstruction> input, MatchResult result)
        {
            var made = input is VariableExpression<CilInstruction> held ? _body.MadeBy(held) : input;
            if (made is null)
                result.IsSuccess = false;
            else
                _shape.Match(made, result);
        }
    }

    private sealed class Trees
    {
        private readonly List<InstructionExpression<CilInstruction>> _expressions = [];
        private readonly Dictionary<CilInstruction, InstructionExpression<CilInstruction>> _byInstruction =
            new(ReferenceEqualityComparer.Instance);

        public Trees(CilMethodBody body)
        {
            // No shape is found in a body Echo cannot lift.
            ControlFlowGraph<Statement<CilInstruction>> lifted;
            try
            {
                lifted = body.ConstructStaticFlowGraph().Lift(new SafeToMove());
            }
            catch (Exception refused) when (refused is not UnsupportedIlException)
            {
                return;
            }

            foreach (var node in lifted.Nodes)
            foreach (var statement in node.Contents.Instructions)
                Index(statement);
        }

        public IReadOnlyList<InstructionExpression<CilInstruction>> Expressions => _expressions;

        public InstructionExpression<CilInstruction>? ExpressionOf(CilInstruction instruction)
        {
            return _byInstruction.GetValueOrDefault(instruction);
        }

        private void Index(AstNode<CilInstruction> node)
        {
            if (node is InstructionExpression<CilInstruction> expression)
            {
                _expressions.Add(expression);
                _byInstruction[expression.Instruction] = expression;
            }

            foreach (var child in node.GetChildren().OfType<AstNode<CilInstruction>>()) Index(child);
        }
    }

    // A label can be moved to another instruction and stay the same object. Its target is therefore recorded too.
    private sealed class Fingerprint
    {
        private readonly (CilInstruction Instruction, CilOpCode OpCode, object? Operand, object? Target)[]
            _instructions;
        private readonly CilInstruction?[] _handlers;

        public Fingerprint(CilMethodBody body)
        {
            _instructions = [.. body.Instructions.Select(one => (one, one.OpCode, one.Operand, TargetOf(one.Operand)))];
            _handlers = HandlerBounds(body);
        }

        public bool Matches(CilMethodBody body)
        {
            var instructions = body.Instructions;
            if (instructions.Count != _instructions.Length || !HandlerBounds(body).SequenceEqual(_handlers))
                return false;

            for (var at = 0; at < _instructions.Length; at++)
            {
                var (instruction, opCode, operand, target) = _instructions[at];
                if (!ReferenceEquals(instructions[at], instruction) || instruction.OpCode != opCode
                                                                    || !Equals(instruction.Operand, operand)
                                                                    || !SameTarget(TargetOf(operand), target))
                    return false;
            }

            return true;
        }

        private static object? TargetOf(object? operand)
        {
            return operand switch
            {
                ICilLabel label => Of(label),
                IList<ICilLabel> labels => labels.Select(Of).ToArray(),
                _ => null
            };
        }

        private static bool SameTarget(object? now, object? then)
        {
            return now is CilInstruction?[] cases && then is CilInstruction?[] were
                ? cases.SequenceEqual(were)
                : ReferenceEquals(now, then);
        }

        private static CilInstruction?[] HandlerBounds(CilMethodBody body)
        {
            return
            [
                .. body.ExceptionHandlers.SelectMany(handler => new[]
                {
                    handler.TryStart, handler.TryEnd, handler.HandlerStart, handler.HandlerEnd, handler.FilterStart
                }).Select(Of)
            ];
        }

        private static CilInstruction? Of(ICilLabel? label)
        {
            return (label as CilInstructionLabel)?.Instruction;
        }
    }
}
