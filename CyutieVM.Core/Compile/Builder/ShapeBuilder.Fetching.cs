using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Vm.TinyVm;

namespace CyutieVM.Core.Compile.Builder;

// A shape has several ways of reading an instruction and chooses one by position.
internal static partial class ShapeBuilder
{
    private sealed partial class Emitter
    {
        private void Fetches()
        {
            var ways = _style.Ways;
            if (ways < 2)
            {
                Fetch(0);

                return;
            }

            var joined = new CilInstruction(CilOpCodes.Nop);
            var heads = new CilInstruction[ways];
            for (var way = 0; way < ways; way++) heads[way] = new CilInstruction(CilOpCodes.Nop);

            Load(_v.Position);
            _il.Add(CilOpCodes.Ldc_I4, 1 + (_style.Shift & 3));
            _il.Add(CilOpCodes.Shr_Un);
            _il.Add(CilOpCodes.Ldc_I4, ways - 1);
            _il.Add(CilOpCodes.And);
            _il.Add(CilOpCodes.Switch,
                heads.Select(ICilLabel (head) => new CilInstructionLabel(head)).ToList());
            Branch(CilOpCodes.Br, heads[0]);

            for (var way = 0; way < ways; way++)
            {
                _il.Add(heads[way]);
                Fetch(way);
                Branch(CilOpCodes.Br, joined);
            }

            _il.Add(joined);
        }

        private void Fetch(int way)
        {
            Arg(0);
            Load(_v.Position);
            AtCell();
            ReadCell(false);
            Store(_v.Word);

            Load(_v.Word);

            // Each way needs its own form or the compiler may merge the blocks.
            switch (way & 3)
            {
                case 1:
                    _il.Add(CilOpCodes.Ldc_I8, 0xFFL);
                    _il.Add(CilOpCodes.And);
                    _il.Add(CilOpCodes.Conv_I4);
                    break;

                case 2:
                    _il.Add(CilOpCodes.Ldc_I4, 56);
                    _il.Add(CilOpCodes.Shl);
                    _il.Add(CilOpCodes.Ldc_I4, 56);
                    _il.Add(CilOpCodes.Shr_Un);
                    _il.Add(CilOpCodes.Conv_I4);
                    break;

                case 3:
                    _il.Add(CilOpCodes.Conv_I4);
                    _il.Add(CilOpCodes.Ldc_I4, 0xFF);
                    _il.Add(CilOpCodes.And);
                    break;
                default:
                    _il.Add(CilOpCodes.Conv_U1);
                    break;
            }

            Store(_v.Raw);

            // The bound is the width of the permutation table because a raw byte is a position in it.
            Load(_v.Raw);
            _il.Add(CilOpCodes.Ldc_I4, Key.OpcodeCount - 1);
            Branch(CilOpCodes.Bgt, _halt);
        }
    }
}
