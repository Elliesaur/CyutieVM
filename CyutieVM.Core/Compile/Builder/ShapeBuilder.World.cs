using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Compile.Describing;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Vm.TinyVm;

namespace CyutieVM.Core.Compile.Builder;

internal static partial class ShapeBuilder
{
    private sealed partial class Emitter
    {
        private void Enter()
        {
            if (_image is null)
            {
                Arg(Entry);
                Store(_v.Position);
                return;
            }

            _il.Add(CilOpCodes.Ldarg, _method.Parameters[0]);
            Store(_v.Image);

            for (var run = 0; run < _v.Bands.Length; run++)
            {
                if (run == 7) continue;

                Load(_v.Image);
                _il.Add(CilOpCodes.Ldc_I8, (long)_image!.CellOf(RecordAt(run)));
                _il.Add(CilOpCodes.Add);
                _il.Add(CilOpCodes.Call, _peek!);
                Store(_v.Bands[run]);
            }

            _il.Add(CilOpCodes.Ldc_I4, (int)Image.Exited);
            Store(_v.Status);

            _il.Add(CilOpCodes.Ldc_I4, 0);
            Store(_v.Region);

            if (_driven)
            {
                Peek(Image.Position);
                _il.Add(CilOpCodes.Conv_I4);
                Store(_v.Position);

                Peek(Image.RegionEnd);
                Store(_v.Bounds);
                Unpack();

                Peek(Image.RegionIndex);
                _il.Add(CilOpCodes.Conv_I4);
                Store(_v.Region);

                return;
            }

            Arg(Entry);
            Store(_v.Position);

            Branch(CilOpCodes.Br, _regions);
        }

        private void Peek(int field)
        {
            Load(_v.Image);
            _il.Add(CilOpCodes.Ldc_I8, (long)_image!.CellOf(field));
            _il.Add(CilOpCodes.Add);
            _il.Add(CilOpCodes.Call, _peek!);
        }

        private void Poke(int field, CilLocalVariable from)
        {
            Load(_v.Image);
            _il.Add(CilOpCodes.Ldc_I8, (long)_image!.CellOf(field));
            _il.Add(CilOpCodes.Add);
            Load(from);
            _il.Add(CilOpCodes.Conv_I8);
            _il.Add(CilOpCodes.Call, _poke!);
        }

        private void Unpack()
        {
            Load(_v.Bounds);
            _il.Add(CilOpCodes.Ldc_I4, 32);
            _il.Add(CilOpCodes.Shr);
            _il.Add(CilOpCodes.Conv_I4);
            Store(_v.Floor);

            Load(_v.Bounds);
            _il.Add(CilOpCodes.Conv_I4);
            Store(_v.Ceiling);
        }

        private void Regions()
        {
            _il.Add(_regions);

            Load(_v.Position);
            _il.Add(CilOpCodes.Ldc_I4, 0);
            Branch(CilOpCodes.Blt, _finish);

            Load(_v.Position);
            CellCount(0);
            _il.Add(CilOpCodes.Conv_I4);
            Branch(CilOpCodes.Bge, _finish);

            Load(_v.Image);
            Load(_v.Position);
            _il.Add(CilOpCodes.Conv_I8);
            _il.Add(CilOpCodes.Call, _fetch!);
            Store(_v.Bounds);

            var held = new CilInstruction(CilOpCodes.Nop);
            Load(_v.Bounds);
            _il.Add(CilOpCodes.Ldc_I8, 0L);
            Branch(CilOpCodes.Bge, held);

            _il.Add(CilOpCodes.Ldc_I4, (int)Image.NoRegion);
            Store(_v.Status);
            Branch(CilOpCodes.Br, _finish);

            _il.Add(held);
            Unpack();

            Peek(Image.RegionIndex);
            _il.Add(CilOpCodes.Conv_I4);
            Store(_v.Region);

            Branch(CilOpCodes.Br, _loop);
        }

        private void Finish()
        {
            _il.Add(_finish);

            Load(_v.Image);
            _il.Add(CilOpCodes.Ldc_I8, (long)_image!.CellOf(Image.Status));
            _il.Add(CilOpCodes.Add);
            Load(_v.Status);
            _il.Add(CilOpCodes.Conv_I8);
            _il.Add(CilOpCodes.Call, _poke!);

            Load(_v.Image);
            _il.Add(CilOpCodes.Ldc_I8, (long)_image.CellOf(Image.StopPosition));
            _il.Add(CilOpCodes.Add);
            Load(_v.Position);
            _il.Add(CilOpCodes.Conv_I8);
            _il.Add(CilOpCodes.Call, _poke!);

            Load(_v.Image);
            _il.Add(CilOpCodes.Ldc_I8, (long)_image.CellOf(Image.ReturnAddress));
            _il.Add(CilOpCodes.Add);
            _il.Add(CilOpCodes.Call, _peek!);
            _il.Add(CilOpCodes.Conv_I4);
            Store(_v.Slot);

            var done = new CilInstruction(CilOpCodes.Nop);
            Load(_v.Slot);
            Arg(Zero);
            Branch(CilOpCodes.Bne_Un, done);

            _il.Add(CilOpCodes.Ldc_I8, 0L);
            _il.Add(CilOpCodes.Ret);

            _il.Add(done);
            Arg(5);
            Load(_v.Slot);
            AtCell();
            ReadCell(false);
            TakeEncoded(() => Load(_v.Slot));
            _il.Add(CilOpCodes.Ret);
        }

        private void CrossOut()
        {
            var zeroBase = new CilInstruction(CilOpCodes.Nop);
            var have = new CilInstruction(CilOpCodes.Nop);

            Load(_v.Image);
            _il.Add(CilOpCodes.Ldc_I8, (long)_image!.CellOf(Image.ReturnAddress));
            _il.Add(CilOpCodes.Add);
            _il.Add(CilOpCodes.Call, _peek!);
            _il.Add(CilOpCodes.Conv_I4);
            Store(_v.Below);

            Arg(1);
            Load(_v.Position);
            AtCell();
            ReadCell(false);

            Arg(5);

            Load(_v.HasRight);
            Branch(CilOpCodes.Brfalse, zeroBase);
            Load(_v.RightRegister);
            _il.Add(CilOpCodes.Conv_I8);
            Branch(CilOpCodes.Br, have);
            _il.Add(zeroBase);
            _il.Add(CilOpCodes.Ldc_I8, 0L);
            _il.Add(have);

            _il.Add(CilOpCodes.Call, _door!);
            Store(_v.Result);

            Arg(5);
            Load(_v.Below);
            AtCell();
            Load(_v.Result);
            PutEncoded(() => Load(_v.Below));
            WriteCell();

            Branch(CilOpCodes.Br, _next);
        }

        private void Arg(int index)
        {
            if (_image is not { } header)
            {
                _il.Add(CilOpCodes.Ldarg, _method.Parameters[index]);
                return;
            }

            switch (index)
            {
                case Floor: Load(_v.Floor); return;
                case Ceiling: Load(_v.Ceiling); return;
                case Region: Load(_v.Region); return;
                case Zero: _il.Add(CilOpCodes.Ldc_I4, (int)_zeroRegister); return;
                default:
                    if (index < _v.Bands.Length)
                    {
                        Load(_v.Bands[index]);
                        return;
                    }

                    Load(_v.Image);
                    _il.Add(CilOpCodes.Ldc_I8, (long)header.CellOf(RecordAt(index)));
                    _il.Add(CilOpCodes.Add);
                    _il.Add(CilOpCodes.Call, _peek!);
                    _il.Add(CilOpCodes.Conv_I4);
                    return;
            }
        }

        private static int RecordAt(int index)
        {
            return index switch
            {
                0 => Image.WordsBase,
                1 => Image.DestinationOffsetsBase,
                2 => Image.SourceOffsetsBase,
                3 => Image.DestinationLiteralsBase,
                4 => Image.SourceLiteralsBase,
                5 => Image.RegistersBase,
                6 or 7 => Image.MemoryBase,
                8 => Image.TablesBase,
                Entry => Image.Entry,
                _ => throw new UnsupportedIlException(null,
                    $"A body reading its world from memory requested argument {index}. No cell of an image holds it.")
            };
        }

        private void AtCell()
        {
            if (_image is null) return;

            _il.Add(CilOpCodes.Conv_I8);
            _il.Add(CilOpCodes.Add);
        }

        private void ReadCell(bool narrow)
        {
            if (_image is null)
            {
                _il.Add(narrow ? CilOpCodes.Ldelem_I4 : CilOpCodes.Ldelem_I8);
                return;
            }

            // Memory cells are full words. A value from a narrower run has to be cut to the width the site expects.
            _il.Add(CilOpCodes.Call, _peek!);
            if (narrow) _il.Add(CilOpCodes.Conv_I4);
        }

        private void WriteCell()
        {
            if (_image is null)
            {
                _il.Add(CilOpCodes.Stelem_I8);
                return;
            }

            _il.Add(CilOpCodes.Call, _poke!);
        }

        private void CellCount(int index)
        {
            if (_image is not { } header)
            {
                Arg(index);
                _il.Add(CilOpCodes.Ldlen);
                return;
            }

            // Values are bounded by the count in the image and memory by the machine's ceiling.
            if (index == 0)
            {
                Load(_v.Image);
                _il.Add(CilOpCodes.Ldc_I8, (long)header.CellOf(Image.Count));
                _il.Add(CilOpCodes.Add);
                _il.Add(CilOpCodes.Call, _peek!);
                return;
            }

            Load(_v.Image);
            _il.Add(CilOpCodes.Ldc_I8, (long)header.CellOf(Image.Cells));
            _il.Add(CilOpCodes.Add);
            _il.Add(CilOpCodes.Call, _peek!);
        }
        private void CheckAddress(CilLocalVariable address)
        {
            // A machine bounds every load and store in its own space.
            if (_image is not null) return;

            if (_style.Unsigned)
            {
                Load(address);
                CellCount(6);
                _il.Add(CilOpCodes.Conv_I8);
                Branch(CilOpCodes.Bge_Un, _throw);
                return;
            }

            Load(address);
            _il.Add(CilOpCodes.Ldc_I8, 0L);
            Branch(CilOpCodes.Blt, _throw);
            Load(address);
            CellCount(6);
            _il.Add(CilOpCodes.Conv_I8);
            Branch(CilOpCodes.Bge, _throw);
        }

        private void Band(CilLocalVariable address)
        {
            BandSelection.Emit(
                _il,
                () => Load(address),
                () => _il.Add(CilOpCodes.Ldc_I8, (long)_memory.FrameCeiling),
                () => Arg(7),
                () => Arg(6));
        }

        private void Unmask(CilLocalVariable address)
        {
            if (_image is not null) return;

            EmitCellMask(address);
            _il.Add(CilOpCodes.Xor);
        }

        private void EmitCellMask(CilLocalVariable address)
        {
            CellMaskEmission.Emit(
                _il,
                _il.Owner,
                _module.CorLibTypeFactory.Int64,
                _seed,
                () => _il.Add(CilOpCodes.Ldc_I8, unchecked((long)_seed)),
                () => Load(address),
                () => _il.Add(CilOpCodes.Ldc_I8, unchecked((long)SeedWords.Step(_seed))),
                () => _il.Add(CilOpCodes.Ldc_I8, unchecked((long)SeedWords.First(_seed))));
        }

        private void Lane(int shift, CilLocalVariable into, bool maskIndirect)
        {
            Load(_v.Word);
            _il.Add(CilOpCodes.Ldc_I4, shift);
            _il.Add(CilOpCodes.Shr_Un);

            var mask = maskIndirect ? 0x7FL : 0xFFL;

            switch ((shift + _style.Shift) % 3)
            {
                case 0 when !maskIndirect:
                    _il.Add(CilOpCodes.Conv_U1);
                    break;
                case 1:
                    // This is the same AND written in De Morgan form.
                    _il.Add(CilOpCodes.Not);
                    _il.Add(CilOpCodes.Ldc_I8, ~mask);
                    _il.Add(CilOpCodes.Or);
                    _il.Add(CilOpCodes.Not);
                    _il.Add(CilOpCodes.Conv_I4);
                    break;
                default:
                    _il.Add(CilOpCodes.Ldc_I8, mask);
                    _il.Add(CilOpCodes.And);
                    _il.Add(CilOpCodes.Conv_I4);
                    break;
            }

            Store(into);
        }
    }
}
