using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Crypto.Primitives;

namespace CyutieVM.Core.Compile.Builder;

// Every dispatch form reaches the same head for the same index.
internal static partial class ShapeBuilder
{
    private sealed partial class Emitter
    {
        private const int EntriesPerWord = 8;

        private const ulong FillerStream = 3UL << 32;

        private void LoadHead()
        {
            var words = (_semantics + EntriesPerWord - 1) / EntriesPerWord;
            var filler = new SeededRandom(_seed, FillerStream);
            var packed = new ulong[words];
            for (var entry = 0; entry < words * EntriesPerWord; entry++)
            {
                var head = entry < _semantics ? (ulong)_reachCounts[entry] : filler.NextUInt64() >> 56;
                packed[entry / EntriesPerWord] |= head << ((entry % EntriesPerWord) * 8);
            }

            if (words == 1)
            {
                _il.Add(CilOpCodes.Ldc_I8, unchecked((long)packed[0]));
            }
            else
            {
                var joined = new CilInstruction(CilOpCodes.Nop);
                var loads = new CilInstruction[words];
                for (var word = 0; word < words; word++) loads[word] = new CilInstruction(CilOpCodes.Nop);

                Load(_v.Semantic);
                _il.Add(CilOpCodes.Ldc_I4_3);
                _il.Add(CilOpCodes.Shr_Un);
                _il.Add(CilOpCodes.Switch, loads.Select(ICilLabel (load) => new CilInstructionLabel(load)).ToList());
                for (var word = 0; word < words; word++)
                {
                    _il.Add(loads[word]);
                    _il.Add(CilOpCodes.Ldc_I8, unchecked((long)packed[word]));
                    Branch(CilOpCodes.Br, joined);
                }

                _il.Add(joined);
            }

            Load(_v.Semantic);
            _il.Add(CilOpCodes.Ldc_I4_7);
            _il.Add(CilOpCodes.And);
            _il.Add(CilOpCodes.Ldc_I4_3);
            _il.Add(CilOpCodes.Shl);
            _il.Add(CilOpCodes.Shr_Un);
            _il.Add(CilOpCodes.Ldc_I8, 0xFFL);
            _il.Add(CilOpCodes.And);
            _il.Add(CilOpCodes.Conv_I4);
            Store(_v.Semantic);
        }

        private void Dispatch()
        {
            var count = _semantics;
            var heads = new CilInstruction[count];
            for (var i = 0; i < heads.Length; i++) heads[i] = new CilInstruction(CilOpCodes.Nop);

            // The table size is a power of two to make folding the index a mask. Unused slots go to the halt.
            var size = 1;
            while (size < count) size <<= 1;
            var twist = Coprime(_style.Twist, size);
            var shift = _style.Shift % size;

            var slots = new CilInstruction[size];
            Array.Fill(slots, _halt);
            for (var semantic = 0; semantic < count; semantic++)
                slots[((semantic * twist) + shift) & (size - 1)] = heads[semantic];

            LoadHead();

            Load(_v.Semantic);
            _il.Add(CilOpCodes.Ldc_I4, twist);
            _il.Add(CilOpCodes.Mul);
            _il.Add(CilOpCodes.Ldc_I4, shift);
            _il.Add(CilOpCodes.Add);
            _il.Add(CilOpCodes.Ldc_I4, size - 1);
            _il.Add(CilOpCodes.And);

            Store(_v.Slot);

            switch (_style.Form)
            {
                case Chain: EmitChained(slots); break;
                case Tree: EmitTested(slots, Highest(slots.Length), 0); break;
                case Halves: EmitHalved(slots); break;
                case Walk: EmitOrdered(slots); break;
                case Fold: EmitFolded(slots); break;
                default: EmitTable(slots); break;
            }

            Branch(CilOpCodes.Br, _halt);

            foreach (var head in Layout(_seed, _semantics))
            {
                _il.Add(heads[head]);
                Handler(_set.Operations[_meaning[head]]);
            }
        }

        private void EmitTable(CilInstruction[] slots)
        {
            Load(_v.Slot);
            _il.Add(CilOpCodes.Switch,
                slots.Select(ICilLabel (head) => new CilInstructionLabel(head)).ToList());
        }

        private void EmitChained(CilInstruction[] slots)
        {
            for (var index = 0; index < slots.Length; index++)
            {
                if (slots[index] == _halt) continue;

                Load(_v.Slot);
                _il.Add(CilOpCodes.Ldc_I4, index);
                Branch(CilOpCodes.Beq, slots[index]);
            }
        }

        private void EmitTested(CilInstruction[] slots, int bit, int prefix)
        {
            if (bit == 0)
            {
                Branch(CilOpCodes.Br, slots[prefix]);
                return;
            }

            var clear = new CilInstruction(CilOpCodes.Nop);
            Load(_v.Slot);
            _il.Add(CilOpCodes.Ldc_I4, bit);
            _il.Add(CilOpCodes.And);
            Branch(CilOpCodes.Brfalse, clear);
            EmitTested(slots, bit >> 1, prefix | bit);
            _il.Add(clear);
            EmitTested(slots, bit >> 1, prefix);
        }

        private static int Highest(int size)
        {
            return size <= 1 ? 0 : size >> 1;
        }

        private void EmitHalved(CilInstruction[] slots)
        {
            var half = slots.Length / 2;
            var upper = new CilInstruction(CilOpCodes.Nop);

            Load(_v.Slot);
            _il.Add(CilOpCodes.Ldc_I4, half);
            Branch(CilOpCodes.Bge, upper);

            Load(_v.Slot);
            _il.Add(CilOpCodes.Switch,
                slots.Take(half).Select(ICilLabel (head) => new CilInstructionLabel(head)).ToList());
            Branch(CilOpCodes.Br, _halt);

            _il.Add(upper);
            Load(_v.Slot);
            _il.Add(CilOpCodes.Ldc_I4, half);
            _il.Add(CilOpCodes.Sub);
            _il.Add(CilOpCodes.Switch,
                slots.Skip(half).Select(ICilLabel (head) => new CilInstructionLabel(head)).ToList());
        }

        private void EmitOrdered(CilInstruction[] slots)
        {
            foreach (var index in Layout(_seed ^ 0xA5A5A5A5A5A5A5A5UL, slots.Length))
            {
                if (slots[index] == _halt) continue;

                Load(_v.Slot);
                _il.Add(CilOpCodes.Ldc_I4, index);
                Branch(CilOpCodes.Beq, slots[index]);
            }
        }

        private void EmitFolded(CilInstruction[] slots)
        {
            var odd = new CilInstruction(CilOpCodes.Nop);

            Load(_v.Slot);
            _il.Add(CilOpCodes.Ldc_I4, 1);
            _il.Add(CilOpCodes.And);
            Branch(CilOpCodes.Brtrue, odd);

            Load(_v.Slot);
            _il.Add(CilOpCodes.Ldc_I4, 1);
            _il.Add(CilOpCodes.Shr);
            _il.Add(CilOpCodes.Switch,
                slots.Where((_, index) => index % 2 == 0)
                    .Select(ICilLabel (head) => new CilInstructionLabel(head)).ToList());
            Branch(CilOpCodes.Br, _halt);

            _il.Add(odd);
            Load(_v.Slot);
            _il.Add(CilOpCodes.Ldc_I4, 1);
            _il.Add(CilOpCodes.Shr);
            _il.Add(CilOpCodes.Switch,
                slots.Where((_, index) => index % 2 != 0)
                    .Select(ICilLabel (head) => new CilInstructionLabel(head)).ToList());
        }
    }
}
