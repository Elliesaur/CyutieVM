# Instruction sets and fusion

An emulator has an instruction set it operates on. That is a fixed list of instructions, an encoding for each and a loop
that fetches, decodes, dispatches and runs them. This page says where CyutieVM has that and where it does not. It also
covers fusion. Fusion turns frequent runs of instructions into single instructions. Read [the generated
engine](generated-engine.md) and [the bench engine](bench-engine.md) first.

## Which paths have an instruction set

There are five paths a program can take.

| Path | Has an instruction set | Who decides its members | Dispatch at run time | Fusion |
|---|---|---|---|---|
| Bench engine, `--instruction-set machine` (default for the bench engine) | Yes | Fixed: eleven operations | A dispatch loop written as IL per build | None |
| Bench engine, `--instruction-set chosen` | Yes | Picked by the seed: 8 to 32 operations | As above | A census of the compiled program |
| Generated engine, programs stored as records | Yes | The program: one kind per distinct operation and learned patterns | A comparison tree over the record's head | Learned patterns |
| Generated engine, Program form `packed-bytes` | Only as data | Fixed: one kind per meaning effect and variant | None. The operation is compiled in. The record supplies its operands | None |
| Generated engine, the other four Program forms | No | Nothing to decide | None. Each block is host IL | None |

The generated engine does not interpret instructions by default. It translates each method ahead of time into IL for the
engine's own routines. This is closer to static binary translation than to emulation. The records path does interpret
instructions. It exists only when a build asks for an instruction set.

Only the bench engine runs a set whose members are picked at random. The other paths have fixed members or take them
from the program and pick only the encoding. `--instruction-set chosen` on the generated engine still picks a set of the
bench engine's kind. Extraction is priced against it. This changes which equal form of each value is chosen. Nothing in
the generated engine executes that set: the records' kinds come from the meaning program the lift produces.

| Path | Fetch | Decode | Dispatch | Execute |
|---|---|---|---|---|
| Bench engine | The dispatch loop reads the next instruction from the decrypted region | Opcode byte, destination, optional source | One of six loop shapes: table, chain, tree, halves, walk, fold | The handler for the opcode |
| Records | The program's routine hashes the position to a table entry and reads the record | The head names a handler. Each handler reads the fields in its own order | A comparison tree picked by the seed | The handler runs one operation or a whole learned pattern |
| `packed-bytes` | The compiled code reads the record at its own position | Lanes are put back in order and the head is checked | None | Compiled into the block routine |
| Other Program forms | None | None | None | Compiled into host IL |

## One method through each path

[Protecting Calc one layer at a time](walkthrough.md) takes the same method through every layer of protection and
through other forms.

This section follows one method through the generated engine's three paths. The excerpts are real output. The sample was
protected with `--nonce 00112233445566778899aabbccddeeff` and `names = "traceable"`. That setting keeps the name each
engine routine was declared with. A normal build gives every routine a random name. The Masking form was fixed as
`xor-rotate-per-site`. `Calc` is marked `NoInlining` to keep it out of `Main`.

```csharp
static long Calc(long a, long b) => (a + b) * a;
```

```
IL_0000: ldarg.0
IL_0001: ldarg.1
IL_0002: add
IL_0003: ldarg.0
IL_0004: mul
IL_0005: ret
```

The lift turns those six instructions into three meaning operations, `Add`, `Multiply` and `Return`. All three
builds print the same output as the original.

### Host IL forms (`program-bodies`)

`Calc` becomes the routine `holdsBlocks1_0`, 4,618 bytes of IL. This is the decompiled routine, condensed and with
readable names for the key reads and masks:

```csharp
// 1. Read key values the engine wrote at start up. Some of them hide the routine's own constants.
long k1 = hostReadsAConstant(706, state), k2 = hostReadsAConstant(710, state), k3 = hostReadsAConstant(711, state);

// 2. Read the running assembly in three ways. What they return is kept masked with an address of this run.
long r1 = ..., r2 = ..., r3 = ...;

// 3. Refuse to run unless entered at the right position. The position is picked by the seed.
ulong k = unmask(readsAConstantFromCells(705, state), keyWords[3]);
if (mixed(position, k) != 1272393238913194947) throw refusal(5163564253353833729);

// 4. Take the arguments. Each arrives as two words: a masked value and its mask.
ulong a = activationTakes(1, 0, state), aMask = maskLeftBehind;
ulong b = activationTakes(1, 1, state), bMask = maskLeftBehind;

// 5. Write 0 to 3 extra values from temporary 7 on. The count comes from a stack address and varies per run.

// 6. Add. The masks change from exclusive or to addition and back. A fresh random word goes into each change.
sum = aWord + bWord; sumMask = aMask + bMask;

// 7. Mask the result for its site (xor, rotate by a key-derived amount, add), write it to register 6 and read it back.
writes1(0, 6, maskSite6(sum, sumMask), state);
ulong t = unmaskSite6(reads1(0, 6, state));

// 8. Multiply. Each word of one side meets each word of the other. The result goes through register 15.
product = tWord * aWord + tWord * aMask + tMask * aWord - ...; productMask = tMask * aMask - ...;
writes2(0, 15, maskSite15(product, productMask), state);

// 9. Return the result through the Activation form. Then return the next position.
activationAnswers(unmaskSite15(reads2(0, 15, state)) ^ ..., 1, state);
activationLeaves(state);
return 2451449130;
```

There are no opcodes here. The method is still well hidden:

- The routine only works when entered at its own position. Any other entry throws.
- No value is stored in the clear. Arguments, temporaries and results are masked with key values derived from the seed.
  Each site has its own way of masking. The `integrity` protection is on by default. It also masks the program's
  constants with readings of the assembly. They are only right in an unpatched one.
- Additions and multiplications are visible. They work on masked words and most of them only keep the masks right.
- Every store goes through the build's Store and Activation forms. Their shape, register count and band layout differ
  from build to build.
- Extra writes whose count changes from run to run make two traces of the same call differ.

### `packed-bytes`

`Calc` becomes the block routine `runsBlocks1_0` and three records. `holdsAProgram1` writes the records when the engine
starts. There are 18 words in three records of six. Each word is the xor of a stored word and a keystream. A multiply
and add advance the keystream word by word. A reading of the assembly hides the address the records are written to. The
block routine checks its entry position as above. It then handles each operation at its record position (18, 24 and 30):

```csharp
long k1 = hostReadsAConstant(705, state);                                   // a key value read on entry
...                                                                         // the entry check as above
landsAt(18, state);
if (recoversAnOperation_s0(18, state) != 2231230128363366824) throw ...;    // checks the head
ulong x = placementFinds0_0(18, 0, state), xMask = maskLeftBehind;          // operands found through the record
ulong y = placementFinds0_0(18, 1, state), yMask = maskLeftBehind;
...                                                                         // the sum on masked words as above
placementHolds0_0(18, sum ^ sumMask ^ keyS, state);                         // result written through the record

landsAt(24, state);
if (recoversAnOperation_s0(24, state) != 2231230128363366762) throw ...;
ulong p = placementFinds0_0(24, 0, state), pMask = maskLeftBehind;
ulong q = placementFinds0_0(24, 1, state), qMask = maskLeftBehind;
...                                                                         // the product
placementHolds0_0(24, product ^ productMask ^ keyR, state);

if (recoversAnOperation_s0(30, state) != 5265247377036029856 + k1) throw ...;    // this head is keyed
activationAnswers(placementFinds0_0(30, 0, state) ^ ..., 18, state);
activationLeaves(state);
return 4182;                                                                // the next position
```

The return's head is compared against a sum with a key value. The value it expects only appears once the key is right.

Changing a record's operand fields changes where the code reads and writes. Changing its head makes the check
fail.

### Programs stored as records (`--instruction-set chosen`)

`Calc` becomes three records. The engine runs them the way an emulator runs instructions. The program routine
`programExecuted1` finds a record and passes it to the executor:

```csharp
// Fetch: hash the position to an entry of the program's table.
ulong entry = 652 + (((position ^ 0x07947013567B378C) * -4371340776765021053) >> 61);
ulong record = placementFinds0(3, entry, state) ^ unmaskFor(entry) ^ 0x8D70FA48C0A824A5;
return programExecutes(record, position, 0, state);
```

```csharp
// Decode and dispatch: unmask the head, mix it under a key and pick a handler.
ulong head = keyedMix(placementFinds0(3, record, state) ^ ...);
if (head < 3634270370447342623)
{
    if (head == 2656731492906589206) return kindHandled1(record, position, key, state);    // Main's host call
    if (head == 3523951931409552704) return kindHandled2(record, position, key, state);    // a return
}
else if (head < 14399121295637177299)
{
    if (head == 3634270370447342623) return kindHandled0(record, position, key, state);    // Main's call of Calc
    if (head == 10834258739787005537) return kindHandled3(record, position, key, state);   // Calc's add
}
else if (head == 14399121295637177299)
{
    return kindHandled4(record, position, key, state);                                     // Calc's multiply
}
throw ...;                                                                                 // an unknown head
```

Some of the numbers are written as a sum or an exclusive or with a reading of the assembly. With `level-bodies = 3` the
same build has 15 handlers and a deeper tree.

Each handler reads its record's fields in an order of its own. It unmasks every field with a constant of its own and a
multiple of the record's key. This is the multiply handler, condensed:

```csharp
ulong f1 = placementFinds0(3, record + 1, state) ^ fieldMask(record + 1) ^ 0xD94D1C941F395E26 ^ key * 4147923662569...;
ulong f6 = placementFinds0(3, record + 6, state) ^ fieldMask(record + 6) ^ 0x03A067883FF5CBD5 ^ key * 4456940993775...;
...                                // fields 5, 2, 7, 4 and 3 in that order
ulong x = placementFinds0(f1, f6, state);               // first operand from where fields 1 and 6 say
ulong y = placementFinds0(f5, f2, state);               // second operand from fields 5 and 2
...                                                     // the product on masked words
placementHolds0(f7, f4, product ^ ..., state);          // result to where fields 7 and 4 say
state.next = f3;                                        // next position from the record
return position;
```

The handler for `Calc`'s add is larger. It has 293 lines of C# and the multiply has 229. The first operation of a
program also takes its arguments. The return handler returns through the Activation form like the other paths.

## The bench engine's instruction set

### The instruction format

An instruction is an opcode, a destination operand and an optional source operand. An operand is a register (out of 64),
an immediate, a memory reference made of a base register and an offset, a jump target or a host call index. `Isa`
(`Select/Isa.cs`) is the one place that writes an instruction of the machine's own set.

The backend always writes in the machine's own idioms and a chosen set translates them. The opcode a program ships with
goes through three steps. `SetEncoder` numbers each idiom by the position of its operation in the set.
`SlotSubstitutionEncoder` (`Protection/Encoding`) rewrites that number into the byte the dispatch loop of the region
expects. On a protected build `KeyedDispatchEncoder` makes the byte depend on where the instruction is. Regions are then
encrypted. The same operation has a different byte in different regions and different builds.

### The machine's own set

`MachineInstructionSet` (`Select/Sets/MachineInstructionSet.cs`) has eleven operations:

| Operation | Notes |
|---|---|
| `add` | Also the move into a cleared register. The only operation that sets the flags the jumps read. |
| `jump if less`, `jump if less or equal` | Together these decide all six comparison senses. |
| `and` | Also clears a register by masking against the register that always reads zero. |
| `not` | With `and`, completes the set's bitwise reach. |
| `shift left`, `shift right` | Shift by the low six bits of the amount. |
| `syscall` | Leaves the program for a host call. |
| `move` | Returns its second operand. No IR node names it. |
| `complement` | The complement of the other operand. |
| `negate` | The two's complement of the other operand. Every subtraction and comparison forms it. |

The runtime defines 22 opcodes (`CyutieVM.Runtime/Vm/Opcode.cs`). The other eleven are `or`, `xor`, `multiply`, the four
divisions and remainders and four more jumps. A chosen set may provide them.

### A chosen set

`InstructionSetSelector.FromSeed` (`Select/Sets/InstructionSetSelector.cs`) picks a set from the seed and the level.

Every set contains `add`, both shifts, the two "less" jumps, a host call and any operations the build requires. A set
that a level of depth reads must also provide `move`, `or`, `xor` and `multiply`. The interpreter at that level depends
on them. The rest is picked from pools of terms. Each pool has its own share of the width so that no group crowds out
the others:

| Group | Pool |
|---|---|
| Bitwise | 12 terms, at least 2 used: `or`, `xor`, `and`, `not`, `nand`, `nor`, `xnor`, `implies`, `and not`, `or not`, `not and`, `complement` |
| Arithmetic | 21 terms, among them `multiply`, `subtract`, `multiply add`, `average`, `reverse subtract`, `negate`, `triple`, `square`, `add shifted twice` and `third` |
| Trapping | `divide`, `divide signed`, `remainder`, `remainder signed`, `modulo`. Used only when the program raises faults |
| Bit movement | `rotate left`, `rotate right`, `swap halves` and fixed shifts by 1, 8 and 32 |
| Conditional | jumps on the other comparison senses |

A term is an expression over the two values an instruction reads. `multiply add` is `(x * y) + x` for example. The set
is then shuffled. An operation's opcode number does not reveal its group.

A set is 32 operations wide unless `[engine.opcode-set] widest` asks for fewer. The width is then picked between what
the set must contain and that ceiling. `--withhold` keeps the named operations out.

The set also has to be usable. It needs at least 8 operations, a host call and a jump for both senses the backend
branches on. Every idiom the backend writes must be a single operation of the set. A set that fails is replaced by
another up to 64 times. The result depends only on the seed. A seed with no usable set in 64 attempts is refused with
the reason the last attempt failed.

### Writing a program in a chosen set

- `SetLowering` gives every IR operation as an expression over the set's operations (`SetTerm`).
- `BitwiseSupport` finds the shortest expression for each of the 16 functions of two bits the set can compute.
- `BranchSupport` plans every comparison sense from the jumps the set has.
- `SetEncoder` maps each idiom the backend writes to one operation of the set.
- `EncodingCostModel` prices a node at one instruction where the set encodes it directly. Extraction prefers those.

`ShapeBuilder` writes each operation's handler from its term. `TermForms` may swap that term for an equal one picked for
each handler. A complement can be written as an exclusive or with all ones or as all ones minus the value.

Depth and per-method placement always use one chosen set per level.

## Fusion in the bench engine

Fusion gives a run of instructions that recurs often enough an opcode of its own. It runs only when the build picks a
set. `--instruction-set chosen` does that and so does any build with a level of depth. The census also runs over the
lowered program on the generated engine. Only the bench engine executes the fused operations.

```mermaid
flowchart TB
    A[Pick the set with one<br/>position held back] --> B[First compile]
    B --> C[Census of the compiled program<br/>FusionPlan.From]
    C --> D{Any run recurs<br/>256 times or more?}
    D -->|no| E[Release the position,<br/>set at full width]
    D -->|yes| F[Fused operation joins the set<br/>with a handler from its term]
    E --> G[Second compile]
    F --> G
```

1. One position of the set is held back (`FusionLimits.ReservedPositions`, 1 by default). The seed then picks the same
   operations in both compiles.
2. The first compile runs with an empty plan.
3. `FusionPlan.From` (`Select/Sets/FusionPlan.cs`) counts candidate runs in the compiled code. The candidates are the
   declared runs in `FusedRun.Vocabulary` and runs that `FusionCandidates` discovers. The declared ones are
   `negate second` (move, not, add one) and `complement` (move, not). A discovered run is consecutive instructions that
   all write one register. It has no jump in it and nothing enters it from elsewhere. It is composed into a single term.
4. A run qualifies if it is at most 3 instructions long and occurs at least 256 times. Qualifying runs are ranked by the
   instructions they save. That is the count times the length minus one. A rarer long run can beat a common pair. The
   name breaks ties.
5. The best runs fill the held positions, join the set through `SetDefinition.With` and get handlers generated from
   their terms. A census that finds nothing releases the positions.
6. The second compile writes the program with the fused operations (`Select/Instructions/CodeGenerator.Fusion.cs`). The
   longest run goes first. The runs are not counted again after that. Each new set would change the counts.

A fused operation has one destination. A run that writes more than one place cannot be fused. The limits are fixed in
`FusionLimits` (`Select/Sets/FusionLimits.cs`) and have no command line option. `--fusion-positions` controls the
generated engine's [learned patterns](#learned-patterns).

## The generated engine without records

The Program form decides how a program is stored.

`block-closures`, `program-bodies`, `fragmented-blocks` and `forward-threaded-blocks` write each block of the program as
host IL. They differ in how they group blocks into routines. There are no opcodes. The JIT compiles those routines like
any other method. The host's own instruction set is the only one involved.

`packed-bytes` also writes the program's blocks as host IL routines. In addition it stores one record per operation in
the constant class. A record is:

| Field | Contents |
|---|---|
| Head | The encoded kind and the operand count. Each is in a lane of the word whose position varies by build. |
| Shape words | Four bits per value naming which class each operand and the result live in. |
| Operand words | Where each operand is stored or its value if it is immediate. |
| Result word | Where the result goes. |

The compiled code for each operation reads its own record. It puts the record's bytes back in order. The order of the
eight byte lanes in a word is picked per build. It checks the head against the kind it expects and raises a refusal if
they differ. It then takes the operands and the result from the record where the Store form puts them.

The kinds are fixed. There is one for each meaning effect, two for each comparison relation, twenty for arithmetic and
one more. The twenty are widths of 1, 8, 16, 32 and 64 bits in four spellings each. Each build picks the number of each
kind (`KindNumbering.Draw` in `Generate/Providers/Program/KindNumbering.cs`). Withheld kinds are numbered last. The
number is multiplied by an odd value and offset within a 256-value space. `packed-bytes` therefore has an instruction
set but nothing dispatches on it. A record of the wrong kind is refused.

## Programs stored as records

A build that asks for an instruction set stores its programs as records that handlers execute (`Generate/Executed`,
`Generate/Emit/ProgramDriver.Executed.cs`). It asks with `--instruction-set chosen`, `--withhold` or the `withheld` and
`widest` keys under `[engine.opcode-set]`. A limit on the opcode set also fixes the Program form as `packed-bytes`. A
program with an operation that has no handler is left to the Program form.

No build uses records or `packed-bytes` unless it asks for them. Both keep the program's constants as data. A log of the
engine's memory shows them and a changed assembly usually fails with an exception. The values the program computes are
hidden in every form. In the other four Program forms the constants are hidden too and a changed assembly gives wrong
results.

### The instruction set

The members come from the program. Each operation gets a key from its effect, its operands, its result and anything its
handler needs to know. The callee of an invocation and the variant slot of a host call are examples. Every distinct key
is one kind (`ExecutedKind`). Every learned pattern is one more kind.

Each kind has `level-bodies` handlers (1 by default). A handler is named by a random nonzero 64-bit number. Under
`level-opcodes canonical` the handlers are numbered in the order they are met. Each handler reads its record's fields in
an order of its own. The seed decides which of its kind's handlers each record names. `widest` caps the number of
handlers. It counts every handler of every kind and every learned pattern. A program that would pass the cap is left to
the Program form.

### The record format

A record starts with its head. That is the number of the handler that runs it. The fields that follow depend on the
kind. The operands come first, each with its class and the value that finds it. The result and the values of any
conditions follow. The next position and each destination are last. Values one step of a learned pattern passes straight
to the next get no field (`ExecutedFlow`). Every field is stored masked. The records of a password guarded program are
sealed under a key the password unlocks.

### Fetch, decode and dispatch

```mermaid
flowchart LR
    P[Position] --> H["xor salt, multiply by<br/>an odd value, take top bits"]
    H --> T[Table entry]
    T --> R[Record]
    R --> D{"Head:<br/>comparison tree"}
    D -->|known number| HD[Handler<br/>reads fields in its order,<br/>runs its steps]
    D -->|unknown| X[Refusal]
    HD --> N[Next position<br/>through the Control form]
```

1. Each program has one routine that covers all its positions. It finds a position's record through a table. The
   position is exclusive-ored with a salt and multiplied by an odd value. The top bits of the product name the entry.
   Each program has its own salt and multiplier. The entries no record uses contain random values.
2. One executor reads the record's head, unmasks it and unseals it if the program is guarded.
3. `DispatchTree` sends the head through a comparison tree whose shape is picked by the seed. Each leaf tests up to
   three numbers for equality. An unknown number raises a refusal.
4. The handler reads its fields and runs its steps through the chosen forms. The operands come from wherever the Store
   form keeps them. It puts the next position where the Control form keeps it and returns.

With `--metamorphic`, a record also stores a turn. Its handler writes the record back under the next turn each time it
runs. Isolated entries are the exception. One entry would read a record another is writing back.

## Learned patterns

Learned patterns are the generated engine's fusion. `LearnedPatterns.Learn` (`Generate/Executed/LearnedPatterns.cs`)
reads every recorded program as a sequence of kind keys. It merges adjacent pairs the way byte pair encoding merges
characters:

1. Count every adjacent pair of kinds that may run together. Two operations may run together under three conditions. The
   first has no successors of its own and does not leave the walk. The second starts no block and is not entered from
   elsewhere. Together they are at most 6 operations.
2. Weigh each pair by what merging it saves. That is two for the dispatch and one for each store and load the handler no
   longer needs. Multiply that by the weight of the position. The weight grows with the number of loops around it.
3. Merge the heaviest pair that occurs at least twice. Do this everywhere it occurs and repeat.
4. Stop when no pair occurs twice or after `fusion-positions` merges. The default is 16. It is fewer when `widest`
   leaves less room.

Ties go to the pair that occurs more often. After that an order picked by the seed decides and then the names. Each
learned pattern becomes a kind whose handler runs its steps one after another. When `level-bodies` is more than one, the
seed gives a pattern kind between one and `level-bodies` minus one handlers.

The two kinds of fusion differ in what they read. The bench engine counts runs of instructions in a compiled program and
keeps only runs of up to three that occur at least 256 times. The generated engine works on the engine-neutral
operations, weighs them by loop depth and accepts a pair seen twice.

## Where to look

Paths are relative to `CyutieVM.Core`.

| Topic | Where to look |
|---|---|
| The machine's own set and its writer | `Select/Sets/MachineInstructionSet.cs`, `Select/Isa.cs`, `CyutieVM.Runtime/Vm/Opcode.cs` |
| Picking a set | `Select/Sets/InstructionSetSelector.cs` |
| Writing a program in a set | `Select/Sets/SetEncoder.cs`, `SetLowering.cs`, `BitwiseSupport.cs`, `BranchSupport.cs`, `EncodingCostModel.cs` |
| Opcode bytes in a region | `Protection/Encoding/SlotSubstitutionEncoder.cs`, `KeyedDispatchEncoder.cs` |
| Handlers written from terms | `Compile/Builder/ShapeBuilder.Generated.cs`, `Select/Sets/TermForms.cs` |
| Fusion in the bench engine | `Select/Sets/FusionPlan.cs`, `FusionCandidates.cs`, `FusedRun.cs`, `FusionLimits.cs`, `Select/Instructions/CodeGenerator.Fusion.cs` |
| The census and the second compile | `Compile/WholeProgramCompiler.cs` (`FusionFor`) |
| `packed-bytes` records, kinds and numbering | `Generate/Providers/Program/PackedBytesProvider.cs`, `KindNumbering.cs`, `RecordClasses.cs` |
| Programs stored as records | `Generate/Executed`, `Generate/Emit/ProgramDriver.Executed.cs`, `Generate/Providers/Program/DispatchTree.cs` |
| Learned patterns | `Generate/Executed/LearnedPatterns.cs`, `PatternSequence.cs` |
| The knobs | `Compile/Options/KnobMeaning.cs` |
