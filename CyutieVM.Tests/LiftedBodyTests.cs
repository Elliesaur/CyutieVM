using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Cil.Patterns;
using Echo.Ast.Patterns;
using Xunit;

namespace CyutieVM.Tests;

public sealed class LiftedBodyTests
{
    private static readonly CaptureGroup<CilInstruction> Made = new("made");

    private static readonly ModuleDefinition Module = ModuleDefinition.FromFile(typeof(LiftedBody).Assembly.Location);

    [Fact]
    public void ABodyIsLiftedOnceUntilItChanges()
    {
        var body = Bodies().First(one => one.Instructions.Any(IsNumber));
        var first = LiftedBody.Of(body);

        Assert.Same(first, LiftedBody.Of(body));

        var changed = body.Instructions.First(IsNumber);
        var (opCode, operand) = (changed.OpCode, changed.Operand);
        changed.OpCode = CilOpCodes.Nop;
        changed.Operand = null;
        try
        {
            Assert.NotSame(first, LiftedBody.Of(body));
        }
        finally
        {
            changed.OpCode = opCode;
            changed.Operand = operand;
        }
    }

    [Fact]
    public void AShapeIsMatchedThroughAVariableAsTheExpressionThatMadeIt()
    {
        var anyValue = ExpressionPattern.Instruction<CilInstruction>().WithAnyArguments().CaptureInstruction(Made);
        var matched = 0;
        foreach (var body in Bodies().Take(1500))
        {
            var lifted = LiftedBody.Of(body);
            foreach (var instruction in body.Instructions)
            for (var depth = 0; depth < 2; depth++)
            {
                if (lifted.Stack.Find(instruction, depth) is not { } producer
                    || lifted.ExpressionOf(producer) is null)
                    continue;

                var match = lifted.Match(anyValue, instruction, depth);
                Assert.True(match.IsSuccess);
                Assert.Same(producer, match.GetCaptures(Made)[0]);
                matched++;
            }
        }

        Assert.True(matched > 5_000);
    }

    private static bool IsNumber(CilInstruction instruction)
    {
        return instruction.IsLdcI4();
    }

    private static IEnumerable<CilMethodBody> Bodies()
    {
        return Module.GetAllTypes().SelectMany(type => type.Methods).Select(method => method.CilMethodBody)
            .OfType<CilMethodBody>();
    }
}
