using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.EGraph;
using CyutieVM.Core.Select;
using CyutieVM.Core.Select.Sets;
using CyutieVM.Core.Front.Cil.Extensions;

namespace CyutieVM.Core.Compile.Builder;

internal static partial class ShapeBuilder
{
    private sealed partial class Emitter
    {
        private void Handler(OperationDefinition operation)
        {
            // A jump would read flags left by the previous operation. An operation that leaves unknown flags cannot
            // become a handler.
            if (operation.Roles.HasFlag(OperationRole.FlagSetter) && operation.Flags == FlagRule.None)
                throw new NotSupportedException(
                    $"The operation {operation.Name} says it leaves the flags a jump reads and does not "
                    + "say which. A handler cannot be written from the claim alone.");

            switch (operation.Group)
            {
                case OperationGroup.External:
                    HostCall();
                    break;
                case OperationGroup.Conditional:
                    Jump(operation.TransfersOn);
                    break;
                default:
                    EmitComputed(operation);
                    break;
            }
        }

        private void EmitComputed(OperationDefinition operation)
        {
            var graph = new Core.EGraph.EGraph();
            var left = graph.Add(new ENode(ENodeOp.Param, [], aux: 0));
            var right = graph.Add(new ENode(ENodeOp.Param, [], aux: 1));

            var root = operation.Term is { } stated
                ? TermForms.Rewritten(stated, _draw).Build(graph, left, right)
                : operation.Build(graph, left, right);

            var swapped = Symmetric(operation) && _draw.Of(2) == 1;

            var writer = new CilWriter(
                _module,
                graph,
                [
                    [new CilInstruction(CilOpCodes.Ldloc, swapped ? _v.Right : _v.Left)],
                    [new CilInstruction(CilOpCodes.Ldloc, swapped ? _v.Left : _v.Right)]
                ],
                forms: _draw);

            foreach (var instruction in writer.Write(root)) _il.Add(instruction);
            _method.CilMethodBody!.Declare(writer.Locals);

            Store(_v.Result);
            if (operation.Flags != FlagRule.None) Flags(operation.Flags);

            Written();
        }

        private static readonly ulong[] Pairs =
            [0, 1, 2, 63, 255, 0x0123456789ABCDEF, 0x8000000000000000, ulong.MaxValue];

        private static bool Symmetric(OperationDefinition operation)
        {
            if (operation.Traps is not null) return false;

            foreach (var first in Pairs)
            foreach (var second in Pairs)
                if (operation.Apply(first, second) != operation.Apply(second, first))
                    return false;

            return true;
        }

        private void Flags(FlagRule rule)
        {
            _il.Add(CilOpCodes.Ldc_I8, 0L);
            Store(_v.Flags);

            var pastZero = new CilInstruction(CilOpCodes.Nop);
            Load(_v.Result);
            Branch(CilOpCodes.Brtrue, pastZero);
            SetFlag(FlagLayout.Bit(_conditions.Zero));
            _il.Add(pastZero);

            var pastSign = new CilInstruction(CilOpCodes.Nop);
            Load(_v.Result);
            _il.Add(CilOpCodes.Ldc_I8, 0L);
            Branch(CilOpCodes.Bge, pastSign);
            SetFlag(FlagLayout.Bit(_conditions.Sign));
            _il.Add(pastSign);

            var pastOverflow = new CilInstruction(CilOpCodes.Nop);
            Load(_v.Left);
            Load(_v.Right);
            Disparity();
            if (rule == FlagRule.Additive) ComplementWord();
            Load(_v.Left);
            Load(_v.Result);
            Disparity();
            _il.Add(CilOpCodes.And);
            _il.Add(CilOpCodes.Ldc_I8, 0L);
            Branch(CilOpCodes.Bge, pastOverflow);
            SetFlag(FlagLayout.Bit(_conditions.Overflow));
            _il.Add(pastOverflow);

            var pastCarry = new CilInstruction(CilOpCodes.Nop);
            if (rule == FlagRule.Additive)
            {
                Load(_v.Result);
                Load(_v.Left);
            }
            else
            {
                Load(_v.Left);
                Load(_v.Right);
            }

            Branch(CilOpCodes.Bge_Un, pastCarry);
            SetFlag(FlagLayout.Bit(_conditions.Carry));
            _il.Add(pastCarry);

            Remember();
        }
    }
}
