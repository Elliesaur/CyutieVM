using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Compile.Describing;
using CyutieVM.Core.Select;
using CyutieVM.Core.Select.Sets;
using CyutieVM.Core.Vm;
using CyutieVM.Core.Vm.TinyVm;

namespace CyutieVM.Core.Compile.Builder;

internal static partial class ShapeBuilder
{
    private sealed partial class Emitter
    {
        private readonly IMethodDescriptor _badAddress;
        private readonly IMethodDescriptor _cross;

        private readonly HeaderLayout? _image;

        private readonly IMethodDescriptor? _peek;

        private readonly IMethodDescriptor? _poke;

        private readonly IMethodDescriptor? _door;

        private readonly IMethodDescriptor? _fetch;

        private readonly CilInstruction _regions = new(CilOpCodes.Nop);

        private readonly CilInstruction _finish = new(CilOpCodes.Nop);
        private readonly CilInstruction _done = new(CilOpCodes.Nop);
        private readonly CilInstruction _halt = new(CilOpCodes.Nop);
        private readonly CilInstructionCollection _il;

        private readonly LaneLayout _lanes;

        private readonly CilInstruction _leftDone = new(CilOpCodes.Nop);

        private readonly CilInstruction _loop = new(CilOpCodes.Nop);
        private readonly MethodDefinition _method;
        private readonly ModuleDefinition _module;
        private readonly CilInstruction _next = new(CilOpCodes.Nop);
        private readonly byte _returnAddress;

        private readonly byte _zeroRegister;

        private readonly RegisterLayout _file;

        private readonly FlagLayout _conditions;

        private readonly int _semantics;

        private readonly int[] _meaning;

        private readonly bool _resolves;

        private readonly int[] _reachCounts;

        private readonly SetDefinition _set;
        private readonly CilInstruction _rightDone = new(CilOpCodes.Nop);
        private readonly FormChooser _draw;

        private readonly MemoryMap _memory;
        private readonly ulong _seed;
        private readonly Style _style;
        private readonly CilInstruction _throw = new(CilOpCodes.Nop);
        private readonly Locals _v;
        private readonly int _variant;
        private readonly CilInstruction _write = new(CilOpCodes.Nop);

        private void Written()
        {
            if (_draw.Of(3) == 1)
            {
                WriteBack(shared: false);

                return;
            }

            Branch(CilOpCodes.Br, _write);
        }

        internal Emitter(
            CilInstructionCollection il,
            Locals locals,
            MethodDefinition method,
            ModuleDefinition module,
            ulong seed,
            int variant,
            Style style,
            byte returnAddress,
            IMethodDescriptor? hostCall,
            SetDefinition? set = null,
            HeaderLayout? image = null,
            bool resolves = true,
            RegisterLayout? file = null,
            bool? driven = null,
            IReadOnlyList<MethodDefinition>? executors = null)
        {
            _resolves = resolves;
            _image = image;

            // A level that runs several bodies reads an image but is driven by the body that dispatched it.
            _driven = driven ?? image is null;
            _executors = executors ?? [];
            _style = style;
            _returnAddress = returnAddress;
            _il = il;
            _v = locals;
            _method = method;
            _module = module;
            _set = set ?? MachineInstructionSet.Definition;
            _semantics = _set.Operations.Count;
            _seed = seed;
            _memory = MemoryMap.FromSeed(seed);
            _variant = variant;
            _draw = new FormChooser(seed, variant);

            _meaning = Meaning(seed, variant, _semantics);
            _reachCounts = new int[_semantics];
            for (var head = 0; head < _meaning.Length; head++) _reachCounts[_meaning[head]] = head;
            _lanes = LaneLayout.FromSeed(seed);

            _file = file ?? RegisterLayout.FromSeed(seed);
            _conditions = FlagLayout.FromSeed(seed);
            _zeroRegister = _file.Zero;

            var factory = module.CorLibTypeFactory;
            _badAddress = factory.CorLibScope
                .CreateTypeReference("System", "IndexOutOfRangeException")
                .CreateMemberReference(".ctor", MethodSignature.CreateInstance(factory.Void))
                .ImportWith(module.DefaultImporter);

            if (image is not null)
            {
                _peek = module.DefaultImporter.ImportMethod(
                    typeof(Mem).GetMethod(nameof(Mem.Peek), [typeof(long)])!);
                _poke = module.DefaultImporter.ImportMethod(
                    typeof(Mem).GetMethod(nameof(Mem.Poke), [typeof(long), typeof(long)])!);
                _fetch = module.DefaultImporter.ImportMethod(
                    typeof(Bridge).GetMethod(nameof(Bridge.Fetch), [typeof(long), typeof(long)])!);
                _door = module.DefaultImporter.ImportMethod(
                    typeof(Bridge).GetMethod(
                        nameof(Bridge.Cross),
                        [typeof(long), typeof(long), typeof(long)])!);
            }

            _cross = hostCall ?? module.DefaultImporter.ImportMethod(
                typeof(Runs).GetMethod(
                    nameof(Runs.Cross),
                    [
                        typeof(object), typeof(int), typeof(long[]), typeof(long[]), typeof(long[]),
                        typeof(ulong), typeof(int)
                    ])!);
        }

        internal void Write()
        {
            Enter();

            _il.Add(_loop);
            SelectFlags();
            Bounds();
            Noise(1);
            Fetches();
            Resolve();
            Noise(2);
            Decode();
            if (_style.SourceFirst)
            {
                Operand(false);
                Operand(true);
            }
            else
            {
                Operand(true);
                Operand(false);
            }

            Dispatch();
            WriteBack(shared: true);

            Tail();
        }

        private void SelectFlags()
        {
            var flags = _file.FlagsRegisters;
            if (flags.Count == 1)
            {
                _il.Add(CilOpCodes.Ldc_I4, (int)flags[0]);
                Store(_v.FlagsRegister);
                PushWord(_file.MaskFor(flags[0]));
                Store(_v.FlagsEncoded);

                return;
            }

            Arg(Region);
            _il.Add(CilOpCodes.Ldc_I4, flags.Count - 1);
            _il.Add(CilOpCodes.And);
            Store(_v.FlagsRegister);

            _il.Add(CilOpCodes.Ldc_I4, (int)flags[0]);
            Load(_v.FlagsRegister);
            _il.Add(CilOpCodes.Ldc_I4, flags[1] - flags[0]);
            _il.Add(CilOpCodes.Mul);
            _il.Add(CilOpCodes.Add);

            PushWord(_file.MaskFor(flags[0]));
            Load(_v.FlagsRegister);
            _il.Add(CilOpCodes.Conv_I8);
            PushWord(unchecked(_file.MaskFor(flags[1]) - _file.MaskFor(flags[0])));
            _il.Add(CilOpCodes.Mul);
            _il.Add(CilOpCodes.Add);
            Store(_v.FlagsEncoded);

            Store(_v.FlagsRegister);
        }

        private void Bounds()
        {
            if (_style.Unsigned)
            {
                // One unsigned compare tests both ends. A position below the floor wraps to a large value.
                Load(_v.Position);
                Arg(Floor);
                _il.Add(CilOpCodes.Sub);
                Arg(Ceiling);
                Arg(Floor);
                _il.Add(CilOpCodes.Sub);
                Branch(CilOpCodes.Bge_Un, _done);
            }
            else
            {
                Load(_v.Position);
                Arg(Floor);
                Branch(CilOpCodes.Blt, _done);
                Load(_v.Position);
                Arg(Ceiling);
                Branch(CilOpCodes.Bge, _done);
            }

            Load(_v.Position);
            CellCount(0);
            _il.Add(CilOpCodes.Conv_I4);
            Branch(CilOpCodes.Bge, _halt);
        }

        private void Resolve()
        {
            // The container writer leaves the opcodes unchanged for such a body.
            if (!_resolves)
            {
                Load(_v.Raw);
                Store(_v.Semantic);
                return;
            }

            // The container writer encodes through the same derivation.
            ExpressionEmission.Emit(
                _il,
                _il.Owner,
                _module.CorLibTypeFactory.UInt64,
                DerivationForms.Choose(
                    DerivationFolding.Fold(
                        SlotDescription.Expression,
                        new Dictionary<string, ulong>(StringComparer.Ordinal)
                        {
                            [SlotDescription.First] = Key.First(_seed),
                            [SlotDescription.Second] = Key.Second(_seed),
                            [SlotDescription.Step] = Key.Step(_seed),
                            [SlotDescription.VariantWord] = Key.Derive(_seed, 0),
                            [SlotDescription.Variant] = (uint)_variant
                        }),
                    _seed),
                new Dictionary<string, Action>(StringComparer.Ordinal)
                {
                    [SlotDescription.Region] = () =>
                    {
                        Arg(Region);
                        _il.Add(CilOpCodes.Conv_U8);
                    },
                    [SlotDescription.Offset] = () =>
                    {
                        Load(_v.Position);
                        Arg(Floor);
                        _il.Add(CilOpCodes.Sub);
                        _il.Add(CilOpCodes.Conv_U8);
                    }
                });

            _il.Add(CilOpCodes.Ldc_I8, (long)(Key.TableCount - 1));
            _il.Add(CilOpCodes.And);
            _il.Add(CilOpCodes.Conv_I4);
            Store(_v.Slot);

            // The index stays i32 because an array is indexed with one.
            Arg(8);
            Load(_v.Slot);
            _il.Add(CilOpCodes.Ldc_I4, Key.WordsPerTable);
            _il.Add(CilOpCodes.Mul);
            Load(_v.Raw);
            _il.Add(CilOpCodes.Ldc_I4, 3);
            _il.Add(CilOpCodes.Shr_Un);
            _il.Add(CilOpCodes.Add);
            AtCell();
            ReadCell(false);

            // The tables are stored masked to hide the permutations from a memory dump.
            Unhold();

            Load(_v.Raw);
            _il.Add(CilOpCodes.Ldc_I4, Key.EntriesPerWord - 1);
            _il.Add(CilOpCodes.And);
            _il.Add(CilOpCodes.Ldc_I4, 3);
            _il.Add(CilOpCodes.Shl);
            _il.Add(CilOpCodes.Shr_Un);
            _il.Add(CilOpCodes.Ldc_I8, 0xFFL);
            _il.Add(CilOpCodes.And);
            _il.Add(CilOpCodes.Conv_I4);
            Store(_v.Semantic);
        }

        private void MixStep(int shift, ulong multiplier)
        {
            Load(_v.Scratch);
            Load(_v.Scratch);
            _il.Add(CilOpCodes.Ldc_I4, shift);
            _il.Add(CilOpCodes.Shr_Un);
            _il.Add(CilOpCodes.Xor);
            _il.Add(CilOpCodes.Ldc_I8, unchecked((long)multiplier));
            _il.Add(CilOpCodes.Mul);
            Store(_v.Scratch);
        }

        private void Decode()
        {
            Lane(_lanes.DestinationKind, _v.LeftKind, true);
            Lane(_lanes.DestinationRegister, _v.LeftRegister, false);
            Lane(_lanes.HasSource, _v.HasRight, false);
            Lane(_lanes.SourceRegister, _v.RightRegister, false);
            Lane(_lanes.SourceKind, _v.RightKind, true);

            _il.Add(CilOpCodes.Ldc_I8, -1L);
            Store(_v.Address);
            _il.Add(CilOpCodes.Ldc_I8, 0L);
            Store(_v.Left);
            _il.Add(CilOpCodes.Ldc_I8, 0L);
            Store(_v.Right);
        }

        private void Operand(bool left)
        {
            var kind = left ? _v.LeftKind : _v.RightKind;
            var number = left ? _v.LeftRegister : _v.RightRegister;
            var into = left ? _v.Left : _v.Right;
            var where = left ? _v.Address : _v.Scratch;
            var done = left ? _leftDone : _rightDone;
            var offsets = left ? 1 : 2;
            var literals = left ? 3 : 4;

            if (!left)
            {
                Load(_v.HasRight);
                Branch(CilOpCodes.Brfalse, done);
            }

            foreach (var which in _style.Kinds)
            {
                var next = new CilInstruction(CilOpCodes.Nop);
                Load(kind);
                _il.Add(CilOpCodes.Ldc_I4, which);
                Branch(CilOpCodes.Bne_Un, next);

                if (which == 0)
                {
                    Load(number);
                    Arg(Zero);
                    Branch(CilOpCodes.Beq, done);
                    EmitUnmasked(number);
                    Store(into);
                }
                else if (which == 1)
                {
                    Arg(literals);
                    Load(_v.Position);
                    AtCell();
                    ReadCell(false);
                    Store(into);
                }
                else
                {
                    Base(number);
                    Arg(offsets);
                    Load(_v.Position);
                    AtCell();
                    ReadCell(true);
                    _il.Add(CilOpCodes.Conv_I8);
                    _il.Add(CilOpCodes.Add);
                    Store(where);
                    CheckAddress(where);
                    Band(where);
                    Load(where);
                    _il.Add(CilOpCodes.Conv_I4);
                    AtCell();
                    ReadCell(false);
                    Unmask(where);
                    Store(into);
                }

                Branch(CilOpCodes.Br, done);
                _il.Add(next);
            }

            _il.Add(done);
        }

        private void HostCall()
        {
            // A level has no port and its host handles the call as a syscall.
            if (_image is not null)
            {
                CrossOut();
                return;
            }

            var zeroBase = new CilInstruction(CilOpCodes.Nop);
            var have = new CilInstruction(CilOpCodes.Nop);

            Arg(14);
            Arg(1);
            Load(_v.Position);
            AtCell();
            ReadCell(true);
            Arg(5);
            Arg(6);
            Arg(7);
            _il.Add(CilOpCodes.Ldc_I8, unchecked((long)_seed));

            Load(_v.HasRight);
            Branch(CilOpCodes.Brfalse, zeroBase);
            Load(_v.RightRegister);
            Branch(CilOpCodes.Br, have);
            _il.Add(zeroBase);
            _il.Add(CilOpCodes.Ldc_I4, 0);
            _il.Add(have);

            _il.Add(CilOpCodes.Call, _cross);
            Store(_v.Result);

            Arg(5);
            _il.Add(CilOpCodes.Ldc_I4, (int)_returnAddress);
            AtCell();
            Load(_v.Result);
            PutEncoded(_returnAddress);
            WriteCell();

            Branch(CilOpCodes.Br, _next);
        }

        private void SetFlag(long bit)
        {
            Load(_v.Flags);
            _il.Add(CilOpCodes.Ldc_I8, bit);
            _il.Add(CilOpCodes.Or);
            Store(_v.Flags);
        }

        private void Remember()
        {
            Arg(5);
            Load(_v.FlagsRegister);
            AtCell();
            Load(_v.Flags);
            PutEncoded(_v.FlagsEncoded);
            WriteCell();
        }

        private void Jump(BranchSense sense)
        {
            var notTaken = new CilInstruction(CilOpCodes.Nop);
            var indirect = new CilInstruction(CilOpCodes.Nop);
            var zeroBase = new CilInstruction(CilOpCodes.Nop);

            Arg(5);
            Load(_v.FlagsRegister);
            AtCell();
            ReadCell(false);
            TakeEncoded(_v.FlagsEncoded);
            Store(_v.Flags);

            Load(_v.Flags);
            _il.Add(CilOpCodes.Ldc_I4, _conditions.Sign);
            _il.Add(CilOpCodes.Shr);
            Load(_v.Flags);
            _il.Add(CilOpCodes.Ldc_I4, _conditions.Overflow);
            _il.Add(CilOpCodes.Shr);
            _il.Add(CilOpCodes.Xor);
            Store(_v.Ordering);

            Load(_v.Flags);
            _il.Add(CilOpCodes.Ldc_I4, _conditions.Zero);
            _il.Add(CilOpCodes.Shr);
            Store(_v.Flags);

            switch (sense)
            {
                case BranchSense.LessOrEqual:
                    Load(_v.Ordering);
                    Load(_v.Flags);
                    _il.Add(CilOpCodes.Or);
                    break;
                case BranchSense.Less:
                    Load(_v.Ordering);
                    Load(_v.Flags);
                    _il.Add(CilOpCodes.Not);
                    _il.Add(CilOpCodes.And);
                    break;
                case BranchSense.Greater:
                    Load(_v.Ordering);
                    Load(_v.Flags);
                    _il.Add(CilOpCodes.Or);
                    _il.Add(CilOpCodes.Not);
                    break;
                case BranchSense.GreaterOrEqual:
                    Load(_v.Ordering);
                    _il.Add(CilOpCodes.Not);
                    break;
                case BranchSense.Equal:
                    Load(_v.Flags);
                    break;
                default:
                    Load(_v.Flags);
                    _il.Add(CilOpCodes.Not);
                    break;
            }

            _il.Add(CilOpCodes.Ldc_I8, 1L);
            _il.Add(CilOpCodes.And);
            Branch(CilOpCodes.Brfalse, notTaken);

            // The indirect flag is the top bit of the destination's kind lane.
            Load(_v.Word);
            _il.Add(CilOpCodes.Ldc_I8, 0x80L << _lanes.DestinationKind);
            _il.Add(CilOpCodes.And);
            _il.Add(CilOpCodes.Ldc_I8, 0L);
            Branch(CilOpCodes.Bne_Un, indirect);
            Arg(1);
            Load(_v.Position);
            AtCell();
            ReadCell(true);
            Store(_v.Position);
            Branch(CilOpCodes.Br, _loop);

            _il.Add(indirect);
            Load(_v.LeftRegister);
            Arg(Zero);
            Branch(CilOpCodes.Beq, zeroBase);
            EmitUnmasked(_v.LeftRegister);
            _il.Add(CilOpCodes.Conv_I4);
            Store(_v.Position);
            Branch(CilOpCodes.Br, _loop);

            _il.Add(zeroBase);
            _il.Add(CilOpCodes.Ldc_I4, 0);
            Store(_v.Position);
            Branch(CilOpCodes.Br, _loop);

            _il.Add(notTaken);
            Branch(CilOpCodes.Br, _next);
        }

        private void WriteBack(bool shared)
        {
            var notRegister = new CilInstruction(CilOpCodes.Nop);

            if (shared) _il.Add(_write);
            Noise(3);
            Load(_v.LeftKind);
            Branch(CilOpCodes.Brtrue, notRegister);
            Load(_v.LeftRegister);
            Arg(Zero);
            Branch(CilOpCodes.Beq, _next);
            Arg(5);
            Load(_v.LeftRegister);
            AtCell();
            Load(_v.Result);
            PutEncoded(() => Load(_v.LeftRegister));
            WriteCell();
            Branch(CilOpCodes.Br, _next);

            _il.Add(notRegister);
            Load(_v.LeftKind);
            _il.Add(CilOpCodes.Ldc_I4, 2);
            Branch(CilOpCodes.Bne_Un, _next);
            Band(_v.Address);
            Load(_v.Address);
            _il.Add(CilOpCodes.Conv_I4);
            AtCell();
            Load(_v.Result);
            Unmask(_v.Address);
            WriteCell();

            // The loop step must follow the shared copy because that copy falls through into it.
            if (!shared) Branch(CilOpCodes.Br, _next);
        }

        private void Tail()
        {
            _il.Add(_next);
            Noise(4);
            Load(_v.Position);
            _il.Add(CilOpCodes.Ldc_I4, 1);
            _il.Add(CilOpCodes.Add);
            Store(_v.Position);
            Branch(CilOpCodes.Br, _loop);

            _il.Add(_done);
            ExitRegion();

            _il.Add(_halt);
            if (_image is null)
            {
                _il.Add(CilOpCodes.Ldc_I4, Halt);
                _il.Add(CilOpCodes.Ret);
            }
            else if (_driven)
            {
                HaltsAway();
            }
            else
            {
                _il.Add(CilOpCodes.Ldc_I4, (int)Image.BadInstruction);
                Store(_v.Status);
                Branch(CilOpCodes.Br, _finish);
            }

            if (_image is null)
            {
                _il.Add(_throw);
                _il.Add(CilOpCodes.Newobj, _badAddress);
                _il.Add(CilOpCodes.Throw);
            }

            // For a driven body the driver finds the regions and finishes.
            if (_image is null || _driven) return;

            Regions();
            Finish();
        }

        private void EmitUnmasked(CilLocalVariable number)
        {
            Arg(5);
            Load(number);
            AtCell();
            ReadCell(false);
            TakeEncoded(() => Load(number));
        }

        private void Base(CilLocalVariable number)
        {
            var zeroBase = new CilInstruction(CilOpCodes.Nop);
            var have = new CilInstruction(CilOpCodes.Nop);

            Load(number);
            Arg(Zero);
            Branch(CilOpCodes.Beq, zeroBase);
            EmitUnmasked(number);
            Branch(CilOpCodes.Br, have);
            _il.Add(zeroBase);
            _il.Add(CilOpCodes.Ldc_I8, 0L);
            _il.Add(have);
        }

        private void Noise(int site)
        {
            for (var n = 0; n < _style.Noise; n++)
            {
                var draw = site * 7 + n * 3 + _style.Shift;
                switch (draw % 3)
                {
                    case 0:
                        _il.Add(CilOpCodes.Ldc_I8, unchecked((long)(_style.Split * (ulong)(draw + 1))));
                        Store(_v.Noise);
                        break;
                    case 1:
                        Load(_v.Position);
                        _il.Add(CilOpCodes.Conv_I8);
                        _il.Add(CilOpCodes.Ldc_I8, unchecked((long)(_style.Split ^ (ulong)draw)));
                        _il.Add(CilOpCodes.Xor);
                        Store(_v.Noise);
                        break;
                    default:
                        Load(_v.Noise);
                        Load(_v.Word);
                        _il.Add(CilOpCodes.Add);
                        _il.Add(CilOpCodes.Ldc_I4, draw % 13 + 1);
                        _il.Add(CilOpCodes.Shl);
                        Store(_v.Noise);
                        break;
                }
            }
        }

        private void Load(CilLocalVariable local)
        {
            _il.Add(CilOpCodes.Ldloc, local);
        }

        private void Store(CilLocalVariable local)
        {
            _il.Add(CilOpCodes.Stloc, local);
        }

        private void Branch(CilOpCode op, CilInstruction target)
        {
            _il.Add(op, new CilInstructionLabel(target));
        }
    }
}
