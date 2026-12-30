using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Select;
using CyutieVM.Core.Vm.TinyVm;

namespace CyutieVM.Core.Compile.Builder;

internal static partial class ShapeBuilder
{
    private sealed partial class Emitter
    {
        private void Disparity()
        {
            ArithmeticForms.ExclusiveOr(_draw, instruction => _il.Add(instruction));
        }

        private void ComplementWord()
        {
            ArithmeticForms.Complement(_draw, instruction => _il.Add(instruction));
        }

        private void Product()
        {
            ArithmeticForms.Product(_draw, instruction => _il.Add(instruction));
        }

        private void Sum()
        {
            ArithmeticForms.Sum(_draw, instruction => _il.Add(instruction));
        }

        private void Difference()
        {
            ArithmeticForms.Difference(_draw, instruction => _il.Add(instruction));
        }

        private void PushWord(long word)
        {
            if (Transparent)
            {
                _il.Add(CilOpCodes.Ldc_I8, word);
                return;
            }

            // Using two parts at every site would leave a run of opcodes that a pattern search can find.
            var parts = 2 + _draw.Of(2);
            var carried = unchecked((long)_draw.Word());

            _il.Add(CilOpCodes.Ldc_I8, carried);
            for (var part = 1; part < parts; part++)
            {
                var last = part == parts - 1;
                var next = last ? word : unchecked((long)_draw.Word());

                switch (_draw.Of(3))
                {
                    case 1:
                        _il.Add(CilOpCodes.Ldc_I8, unchecked(next - carried));
                        Sum();
                        break;
                    case 2:
                        _il.Add(CilOpCodes.Ldc_I8, unchecked(carried - next));
                        Difference();
                        break;
                    default:
                        _il.Add(CilOpCodes.Ldc_I8, carried ^ next);
                        Disparity();
                        break;
                }

                carried = next;
            }
        }

        private void BuildEncoded(Action pushRegister, CilLocalVariable into)
        {
            if (_draw.Of(2) == 0)
            {
                PushWord(_file.Stride);
                pushRegister();
                _il.Add(CilOpCodes.Conv_I8);
            }
            else
            {
                pushRegister();
                _il.Add(CilOpCodes.Conv_I8);
                PushWord(_file.Stride);
            }

            Product();
            PushWord(_file.Offset);
            Disparity();
            Store(into);
        }

        private void PutEncoded(Action pushRegister)
        {
            if (Transparent) return;

            BuildEncoded(pushRegister, _v.RegisterValue);
            PutEncoded(_v.RegisterValue);
        }

        private void PutEncoded(CilLocalVariable holding)
        {
            if (Transparent) return;

            PushWord(_file.Multiplier);
            Product();
            Load(holding);

            if (_file.StepsAfterXor)
            {
                Disparity();
                Load(holding);
                Difference();

                return;
            }

            Sum();
            Load(holding);
            Disparity();
        }

        private void PutEncoded(byte register)
        {
            if (Transparent) return;

            PushWord(_file.MaskFor(register));
            Store(_v.RegisterValue);
            PutEncoded(_v.RegisterValue);
        }

        private void TakeEncoded(byte register)
        {
            if (Transparent) return;

            PushWord(_file.MaskFor(register));
            Store(_v.RegisterValue);
            TakeEncoded(_v.RegisterValue);
        }

        private void TakeEncoded(Action pushRegister)
        {
            if (Transparent) return;

            BuildEncoded(pushRegister, _v.RegisterValue);
            TakeEncoded(_v.RegisterValue);
        }

        private void TakeEncoded(CilLocalVariable holding)
        {
            if (Transparent) return;

            Load(holding);

            if (_file.StepsAfterXor)
            {
                Sum();
                Load(holding);
                Disparity();
            }
            else
            {
                Disparity();
                Load(holding);
                Difference();
            }

            PushWord(_file.InvertMultiplier());
            Product();
        }

        private bool Transparent =>
            _file.Multiplier == 1 && _file.Offset == 0 && _file.Stride == 0;

        private void Unhold()
        {
            _il.Add(CilOpCodes.Ldc_I8,
                unchecked((long)Key.Step(_seed)));
            _il.Add(CilOpCodes.Xor);
        }
    }
}
