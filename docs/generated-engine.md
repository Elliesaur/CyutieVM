# The generated engine

The generated engine is the default backend. It has no interpreter written in advance. For each build it works out which
jobs the engine has to do and uses the seed to pick one way of doing each. It writes the resulting engine as IL into the
protected assembly. Each method is written as a program for that engine.

Read [CIL to IR](cil-to-ir.md) first: this page starts from the hardened IR that page ends with. The
[engine compiler](engine-compiler.md) page compares this backend with the [bench engine](bench-engine.md).

## Requirements and forms

A requirement is one job every engine has to do. Storing values is one. Knowing which operation comes next is another. A
form is one way of doing a requirement. The Store requirement can be met with a register file, an operand stack or the
host's own locals. Each of those is a form.

Every form has a name. The build report's `forms` lines list the name the seed picked for each requirement. A form is
served by a provider (`IFormProvider`). The provider owns both halves of its form: the reader that goes into the engine
and the parameters the compiler writes programs against. One component writes both sides and they always match.

```mermaid
flowchart LR
    R[Requirement<br/>e.g. Store] --> F1[register-file-and-cells]
    R --> F2[operand-stack-and-cells]
    R --> F3[host-locals-and-cells]
    R --> F4[locals-by-halves-and-cells]
    F2 -. picked by the seed .-> C[FormChoice<br/>form + parameters]
    C --> RD[Reader written<br/>into the engine]
    C --> WR[Parameters the lowering<br/>and the drive write against]
```

## The requirements under their usual names

The requirements are the parts every virtual machine has. An interpreter, a bytecode VM and a CPU emulator all
decode instructions, keep registers and memory, track the next instruction, push a frame on a call, raise
exceptions and call out to the host. If you have written one, you know these jobs under other names.

The generated engine names each requirement after the job. Many of its forms do the job without the usual mechanism. The
usual name for Program is bytecode. Here every form writes the program's blocks as host routines and none dispatches on
an opcode. A program is interpreted from an instruction set only when the build asks for one (see [Instruction sets and
fusion](instruction-sets.md)). The usual name for Store is registers and memory. One of its forms keeps temporaries in
the host's own locals and has no register array.

| Requirement | Usual name in a VM or emulator | How the forms can differ |
|---|---|---|
| Program | Bytecode or instruction set with fetch, decode and dispatch. | Every form compiles blocks to host routines. `packed-bytes` adds a record per operation that the compiled code checks. Only programs stored as records are dispatched. |
| Store | Registers and memory. They are often kept together as the VM context. | `host-locals-and-cells` keeps temporaries in host locals instead of a register array. |
| Extent and lifetime | The memory layout: registers for temporaries, the stack, the heap and the data segment or constant pool. | `separate-extents` gives each lifetime class its own extent instead of one address space. |
| Control | The program counter or instruction pointer, branches and the dispatch loop. | `next-in-store-by-turned-word` keeps the next position in a store location as a rotated word keyed by the position. |
| Activation | The call stack, stack frames and the calling convention. | `linked-records` keeps each activation as a record in dynamic storage linked to its caller. There is no contiguous stack. |
| Faults | Exceptions, traps, interrupts and unwinding the stack to a handler. | `sentinel-answer` returns a fault as a sentinel value that the caller checks. |
| Suspension | Coroutines, continuations or saving and restoring a context. | Every form saves a context. They differ in where it is and in what names it: a run of cells, a dynamic record or cells taken from a free list. |
| Boundary | System calls, native calls or a foreign function interface (P/Invoke, JNI). In an emulator, a trap out to the host. | Every form is a host call. They differ in grouping, from one call per service (`numbered-host-calls`) to one call for everything with a selector (`one-entry-with-selector`). |
| Identity | Type tags, object headers and runtime type information. | `own-extent` tells references apart by the extent they are in. No tag is stored. |
| Readiness | Lazy loading or lazy initialisation. In a packer, code decrypted on first use. | `block-chained-regions` keys each part by the route that reached it. Parts open only in the order the program runs them. |
| Isolation | Per-thread interpreter state. It lets two threads enter the VM at once. | `pooled-blocks` takes each entry's state from a pool shared by every thread. |
| Seed | No equivalent in an ordinary VM. A virtualising protector calls it the per-build key or mutation seed. | `split-recovery` needs two runs of the stored material to recover it. The bytes of one run do not give it away. |
| Masking | No equivalent in an ordinary VM. A virtualising protector calls it encrypted registers or an encrypted VM context. | `xor-rotate-per-site` stores each value rotated by an amount its site decides. Each lifetime class composes it differently. |
| Progress | Correctness. In an emulator this is accuracy: the program behaves as it would on the real machine. | No form serves it. It is what the tests check. |

Most of these are jobs any VM does. Seed and Masking exist only to make the engine harder to read. Readiness is ordinary
lazy loading. Here it keeps guarded or staged code encrypted until it is reached.

The [bench engine](bench-engine.md) is built the usual way with an instruction set, 64 registers, dispatch loops and a
`Syscall` opcode. Read it to see the familiar names in code.

## The pipeline

```mermaid
flowchart TB
    subgraph Choose ["Before any method is lowered"]
        direction TB
        SC[ModuleFacts.Scan<br/>read the assembly] --> RS[RequirementSet.FromScan<br/>which requirements]
        RS --> DR[FormComposer.Draw<br/>one form per requirement]
        DR --> CK[FormComposer.Check]
        CK --> AD[DescriptionEngineAdapter<br/>geometry, prices, acceptance]
    end

    subgraph PerMethod ["Each method"]
        direction TB
        LO[Lower and extract<br/>against the adapter] --> ML[MeaningLift<br/>engine-neutral program]
    end

    subgraph Write ["Writing the engine"]
        direction TB
        FT[Fitted<br/>re-check with measured bounds] --> EE[EngineEmitter<br/>write every reader]
        EE --> PD[ProgramDriver<br/>write every program]
        PD --> VF[EmissionVerifier]
    end

    Choose --> PerMethod --> Write --> SH[Module shaping]
```

## Choosing the engine

`TargetEngine.For` (`Generate/Forms/TargetEngine.cs`) picks the backend once per build. For the generated engine it
scans the module with `ModuleFacts.Scan` and records whether the assembly's code may be entered from two threads at
once. It then builds a `DescriptionEngineAdapter` (`Generate/Forms/DescriptionEngineAdapter.cs`).

The adapter does the choosing in its constructor:

1. It applies the limits from the config and the instruction set options to get an envelope (`KnobMeaning.Apply`).
2. It derives the requirement set from the scan (`RequirementSet.FromScan`).
3. It picks a description with `FormComposer.Draw` or uses the one supplied with `--engine-forms`.
4. On a protected build it watermarks the description.
5. It runs `FormComposer.Check` on the result.

Lowering then asks the adapter through `ITargetEngine` where values live, what each operation costs and what it accepts
(`EngineAcceptance`). The costs are in a `FormCostTable` built from each chosen form's `CostOf`. Lowering does not need
to know which backend it is.

The engine is chosen before anything is lowered because lowering needs to know all this. Nothing has been measured at
that point. The set is built with an unbounded activation depth and one host call.

## The requirements

`Requirement` (`Generate/Requirements/Requirement.cs`) lists fourteen.

| Requirement | What every form must do | In the set when |
|---|---|---|
| Seed | Recover the one seed every choice came from. | always |
| Extent and lifetime | Give each value one of four lifetimes (temporary, activation, dynamic, constant) and keep it for exactly that long. | always |
| Store | Return what was last written to a location. Two locations overlap only where the program says so. | always |
| Masking | Store values encoded without storing how to decode them. | always |
| Program | Let the engine recover the program's operations. Each has one effect from a fixed list. | always |
| Control | Find the next operation and send jumps to the right place. | always |
| Activation | Call part of the program and return from it. Check a limit on nesting. | always (the entry is one activation) |
| Boundary | Convert values for .NET and back. | always (the entry is one host call) |
| Progress | Behave as the original does. This includes throwing and never ending. | always (no form serves it) |
| Identity | Tell a .NET object from an engine address and one type from another without storing names. | the entry takes or returns a reference. Or the code asks a type question, compares references or calls something with a reference in its signature |
| Faults | Raise a fault and unwind the calls until a handler accepts it. | a method has a handler or a type has a static constructor. Or an instruction can fault (division, casts, allocation, field and element access, overflow checks, `callvirt`, `throw`) |
| Suspension | Stop an activation and enter its program again later with the same inputs. | the code calls an async method builder |
| Readiness | Keep part of the program locked until its condition is met. | the build stages regions. Password guarded code does this |
| Isolation | Give each entry its own state where two may run at once. | the assembly's code may be entered from two threads at once |

`ModuleFacts` (`Generate/Requirements/ModuleFacts.cs`) reads these facts off the IL of the assembly's own types.
`RequirementSet` (`Generate/Requirements/RequirementSet.cs`) contains the requirements together with the bounds the
forms read. These are the activation depth, the host call count, the faults, the .NET members, the number of types to
tell apart and the number of suspensions open at once.

A requirement that is not in the set has no machinery in the engine. A program of arithmetic and one host call
gets an engine with no fault representation, no suspension and no staging.

There is no Nesting requirement. Depth is built by protecting each level's output again (`LevelChain`). No engine has to
read another level's program. See [Protections](protections.md#depth).

## The order forms are picked in

`FormDependencies` (`Generate/Forms/FormDependencies.cs`) fixes the order forms are picked in and which requirements a
form may rely on. A form can only ask things of requirements picked before it.

```mermaid
flowchart BT
    Seed
    Extent[Extent and lifetime]
    Masking --> Seed
    Store --> Extent
    Store --> Seed
    Store --> Masking
    Program --> Store
    Program --> Extent
    Program --> Seed
    Control --> Program
    Control --> Store
    Control --> Seed
    Activation --> Store
    Activation --> Extent
    Activation --> Control
    Faults --> Activation
    Faults --> Store
    Faults --> Program
    Suspension --> Activation
    Suspension --> Store
    Suspension --> Extent
    Boundary --> Store
    Boundary --> Activation
    Identity --> Store
    Identity --> Extent
    Identity --> Boundary
    Readiness --> Seed
    Readiness --> Program
    Readiness --> Store
    Isolation --> Extent
    Isolation --> Store
    Isolation --> Activation
```

An arrow points from a requirement to one it may build on. The order is Seed, Extent and lifetime, Masking, Store,
Program, Control, Activation, Faults, Suspension, Boundary, Identity, Readiness, Isolation. The class checks this when
it loads. The order has to be a topological order of the graph. Every requirement except Progress has to have a place.
Nothing may build on itself.

Isolation comes last so that adding it to a build does not change which other forms are picked.

## Picking and checking forms

`FormComposer.Draw` (`Generate/Forms/FormComposer.cs`) goes through the requirements in that order. For each requirement
it takes two values from the seed. One picks the form and one is for that form's own parameters. It takes both values
even when the set does not need that requirement. Adding or removing one requirement therefore never changes the form
picked for any other.

For a requirement the set needs, the composer:

1. takes the forms the envelope permits (a fixed form is taken alone),
2. drops forms that do not fit the set's bounds (`IFitsSet`), unless that would leave none,
3. picks one with the first value and lets that provider choose its parameters with the second,
4. checks that the parameters publish exactly the capabilities the provider declares,
5. checks that every need (`FormNeed`) of the provider is published by a form already chosen.

If a need fails here, the forms were registered wrongly. `FormCatalog.Providers` (`Generate/Forms/FormCatalog.cs`) lists
every provider. The constructor refuses a catalog with only one form for a requirement, a need outside the dependency
graph or a need only some forms beneath can meet. Whatever one form needs of a requirement beneath it, every form of
that requirement must provide. Every combination of forms is therefore a working engine.

`FormComposer.Check` runs on every description, including one you supply. On top of the checks above it refuses a
description that:

- chooses no form for a requirement the set needs or a form for one it does not,
- fixes a form for a requirement the engine does not serve,
- has a Program form that cannot recover an effect the programs use,
- has a Seed form whose recovery gives the same value for two different runs of material,
- has a Masking form that would show up in a dump of the store. It stores one value as the same word at two positions or
  the first few values as a run with a constant step. `Draw` picks again when it meets one of these.

## The forms

Each form is under `Generate/Providers/<Requirement>/`. Its `Name` constant is the name the report prints and
`permitted-forms` takes.

| Requirement | Form | What it does |
|---|---|---|
| Seed | `recovered-from-material` | Recovers the seed from stored material in one run of the digest. |
| | `split-recovery` | Combines two runs of the digest. The bytes of one run do not give the seed. |
| | `folded-runs` | Folds several digest values over the material one onto the next. |
| | `any-three-shares` | The seed is split into five shares that are new in each run. Any three derive a word together. No sum is ever the seed. |
| | `treasure-walk` | The seed fills a table of 256 words and is forgotten. A word is gathered on a walk through the table. |
| Extent and lifetime | `four-bands` | The four lifetime classes as ordered bands of one space. |
| | `separate-extents` | Each class in its own extent at its own origin. |
| | `interpolated-bands` | Bands of one space. A polynomial over the class computes each origin. |
| | `moving-day` | The bands of `interpolated-bands`. Every array of numbers is indexed in another order in each run. |
| | `confetti` | As `interpolated-bands`. Each group of 512 cells is shuffled in a way of its own. Each run shuffles them anew. |
| Store | `register-file-and-cells` | Low temporaries in a register file whose size varies by build. Everything else in cells. |
| | `operand-stack-and-cells` | Temporaries on an operand stack. Everything else in cells. |
| | `host-locals-and-cells` | Temporaries in the host's own locals. Everything else in cells. |
| | `locals-by-halves-and-cells` | Low temporaries in host locals split by halves. Everything else in cells. |
| | `reshuffled-cells` | Temporaries in two decks of cells. A formula drawn at run time deals them and every access moves one to the new deck. Everything else in cells. |
| Masking | `affine-per-site` | Multiplied by an odd value and combined with a value from the site. |
| | `xor-rotate-per-site` | Rotated by a value from the site. Each class composes it differently. |
| | `xor-add-per-site` | An exclusive or and an add over two site values. The order differs for each class. |
| | `chain-per-site` | A random chain of three to five steps that add, subtract, multiply, rotate or fold. Every class of every storage has its own chain. |
| | `halves-over-halves` | Each half of a value is masked with a mix of the other half, four or five times. Two values at one place do not show how they differ. |
| | `new-coat-every-time` | A chain of steps. A temporary also gets another mask on top each time it is read or written. |
| | `fresh-paint` | The chain of `chain-per-site`. Every class of values is keyed by the run. What the build stored is masked again when the program starts. |
| Program | `packed-bytes` | Host routines and a packed record per operation. The code checks the record and takes its operands from it. Used only by a build that names it. |
| | `phone-book` | One routine for each block. The next one is called by an address from a table that is filled in another order in each run. Numbers and addresses are hidden. |
| | `two-faced-code` | One routine for two blocks. They share what is alike. Elsewhere both numbers, places or operations are there and a bit of the block number picks one. |
| | `block-closures` | Host routines that take the position. Each closes over a spread of blocks. |
| | `program-bodies` | Host routines that take the position. Each is a run of blocks. |
| | `fragmented-blocks` | One routine that reaches each block as a chain of fragments. |
| | `forward-threaded-blocks` | Routines where a block that leaves forward reaches its successor itself. |
| Control | `next-in-store-by-target-table` | The next operation in a store location. A table of targets redirects it. |
| | `next-in-host-local-by-computed-offset` | The next operation in a location of its own. A value computed from the position redirects it. |
| | `next-in-store-by-turned-word` | The next operation in a store location. A rotated word keyed by the position redirects it. |
| | `rolling-code` | Names as in `next-in-store-by-turned-word`. The next position is kept under a code that is used once. |
| | `three-clocks` | Names as in `next-in-store-by-turned-word`. The next position is kept as three remainders. Each has a random multiple added. |
| Activation | `explicit-frame-band` | Each activation is a record in a band above the record that entered it. |
| | `linked-records` | Each activation a dynamic record linked to the one that entered it. |
| | `torn-records` | The same records. A formula drawn for each call gives every value its place and a random gap lies in front. |
| | `hidden-way-back` | As `linked-records`. The records are visited in an order that is drawn for each entry. No record says who entered it. The way back is calculated. |
| | `answer-apart-records` | Linked dynamic records. The result is kept apart from every record. |
| | `answer-on-a-stack` | The same records. The results are kept on a stack. |
| Faults | `carrier-and-clause-table` | A fault stored as its chain bits. A table of positions gives the receiver. |
| | `sentinel-answer` | A fault returned as a sentinel the caller checks. |
| | `sentinel-over-chain-bits` | A sentinel with the fault's chain bits. It is accepted where the receiver's bit matches. |
| | `two-lamps` | As `sentinel-answer`. Two random words tell if a fault walks. The name of the fault is two halves from where it is raised to where it is caught. |
| | `secret-handshake` | As `sentinel-answer`. A fault gets another number each time. A receiver sees if it is one of its own only after a multiplication. The number is never whole in memory. |
| Suspension | `state-in-cells` | Stopped state in a run of cells. The slot and position name it. |
| | `state-in-dynamic-record` | Stopped state in a dynamic record. The address names it. |
| | `state-off-a-free-list` | Stopped state in cells. The slots come from a free list. |
| | `sealed-letter` | As `state-in-dynamic-record`. Each method that stops gets a new number. It is part of the name and seals every saved word. |
| | `musical-chairs` | As `state-in-dynamic-record`. Each method that stops gets a new number. It is part of the name and says which value is where. |
| Boundary | `numbered-host-calls` | One port of host calls. Each has its own number. |
| | `one-entry-with-selector` | One host call for every service. A selector tells them apart. |
| | `one-time-letters` | One host call for every service. Every part of a request and its result are sealed with a number that is used once. |
| | `borrowed-hands` | One host call for every service. A framework helper such as `Array.ForEach` runs it. Each request picks another helper. Not used with `--depth`. |
| | `grouped-entries` | A few host calls. Each is shared by a group of services with a selector. |
| Identity | `tagged-word` | A tag tells a host object from a location. An instance stores its type's key. |
| | `own-extent` | Every reference is in an extent of its own. The extent tells values apart. |
| | `multiplied-mark` | A host object is marked by multiplying its number. A type's key is stored rotated. |
| | `types-as-primes` | A type is stored as a product of primes. One belongs to the type and one to each base or interface it shares. A type test asks if a prime divides it. |
| | `types-on-a-map` | A type is stored as a place on a hidden map. The types behind one base or interface are next to each other. A type test asks if a place is in an area. |
| Readiness | `block-chained-regions` | A part is keyed by the route that reached it. The condition is the run order. |
| | `per-region-independent-keys` | Each part has a key of its own that no other part leads to. |
| | `tree-chained-regions` | A part's key is stepped from its parent's. A part waits on those above it. |
| | `broken-key` | As `per-region-independent-keys`. A key is kept in two halves until its part is opened. After that the engine has none. |
| | `room-by-room` | As `per-region-independent-keys`. The key of a part also needs a digest of the part opened before it. |
| Isolation | `stacked-blocks` | Each thread keeps a stack of blocks. One is created per depth and reused. |
| | `fresh-blocks` | A fresh block per entry. It is copied from the opening block and discarded after. |
| | `pooled-blocks` | Blocks taken from a pool shared by every thread and returned after. |
| | `two-notebooks` | As `stacked-blocks`. Every word the engine keeps for a thread is split over two objects. Each write splits it in another way. |
| | `hot-desking` | As `stacked-blocks`. The words the engine keeps for a thread move to other places after 32 to 63 writes. |

## Lifting methods to engine-neutral programs

Lowering and extraction run as in [CIL to IR](cil-to-ir.md). The chosen forms give the prices. `MeaningLift`
(`Generate/Lift`) then reads each method's schedule (`ScheduleLift`) and `MeaningAssembler` builds a `MeaningProgram`
from it. A meaning program names no cell, register, opcode or offset. It is a list of operations. Each has one effect
from a closed set (`Generate/Meaning/MeaningEffect.cs`):

| Group | Effects |
|---|---|
| Arithmetic and bits | `Add`, `Subtract`, `Multiply`, `Divide`, `Remainder`, `And`, `Or`, `Xor`, `Complement`, `ShiftLeft`, `ShiftRight` |
| Choosing | `Compare`, `Select` |
| Store and extent | `Read`, `Write`, `Allocate`, `Release` |
| Activation | `Invoke`, `Return` |
| Boundary | `Cross`, `Convert` |
| Faults | `Raise`, `Accept` |
| Regions | `Enter`, `Leave`, `Hold` |
| Suspension | `Suspend`, `Resume` |
| Identity | `Distinguish` |
| Readiness | `Ready` |

`Enter` and `Leave` mark where a `try` with a `finally` begins and ends. `Hold` keeps a part of the fault that unwound
into the `finally`. The `Leave` that ends it needs this to raise the fault again.

Each value has a lifetime class (`LifetimeClass`: temporary, activation, dynamic, constant). The forms decide where each
class is stored. A method the lift cannot express raises a `MeaningLiftRefusal` with the reason. The method keeps its
original IL under a new name.

## Checking the programs still fit

The engine was chosen before the lift measured anything. Once every method is lifted,
`WholeProgramCompiler.GenerateEngine` (`Compile/WholeProgramCompiler.Stub.cs`) scans the programs (`ProgramFacts.Scan`)
and calls `DescriptionEngineAdapter.Fitted` with the measured activation depth, host calls, faults and host members.

`Fitted` re-derives the description over those bounds and requires every requirement to land on the same form the
lowering wrote for. If any form differs, the build stops with a `FormCompositionException`. The programs would no longer
match the engine. The fitted description is the one that is emitted and written out for reuse (see [Limiting or fixing
forms](#limiting-or-fixing-forms)).

`GenerateEngine` also gathers what the emitter needs: the pooled text and literal runs, the opened heap, the programs
the password seals and the variant assignment.

## Writing the engine and its programs

`EngineEmitter.Emit` (`Generate/Emit/EngineEmitter.cs`) walks the fitted description and writes the engine into a holder
type in the module. The order matters. The comments in `Emit` say where.

1. Clone the algorithms the artifact keeps (`AlgorithmClones`), such as the digest and the cipher.
2. Declare the collected heap (`ManagedHeap`) where the build has one.
3. Choose the key bytes and declare the readings of the running image (`ImageReading`).
4. Declare what the set requires of the fault object, the per-run word, the refusal entries and the name fold.
5. Declare the .NET method behind every host call (`UsedEntries`).
6. Emit the reader of every chosen form through its provider's `EmitReader` into an `IlTarget`. Stage the key bytes a
   password guarded program needs.
7. Write the .NET method behind every host call. This follows the readers because it may use the Store form's.
8. Drive the programs. `ProgramDriver` (`ProgramDriver*.cs`) walks each meaning program and writes every
   operation through the form that serves its effect.
9. Run the isolating pass, write the collector, decide where the engine's state is kept and split long bodies
   (`BodySplitter`).
10. Shape the bodies, drop routines nothing reaches, compact bodies and share locals. In a build with anti-debug, mark
    every body to be compiled with full optimisation at once. Then write tail calls and divide the routines among
    types.
11. Verify every emitted body (`EmissionVerifier`).
12. Write the method that reads the whole image. The image writer fills in what each reading is compared with once the
    file is laid out. Members of the cloned algorithms that nothing calls are then removed.

`MeaningTarget` is a second `IEngineTarget` that writes meaning programs instead of IL. `PathChecks` runs a small
dispatch written that way before a build writes one whose numbers depend on the path. It confirms that only the right
paths are accepted. The unit tests check the masked arithmetic the same way.

### Variants

`--variant N` gives the engine a run of N slots (`SlotRun`). `VariantAssignment` divides each program into stretches and
assigns each stretch to a slot. Every slot gets its own reader with its own decoding.

Slots differ only in how they read. Only the forms that read are emitted per slot: Program, Control and Boundary. Every
other form is emitted once for the whole engine. Two slots have to agree on a cell, a seed or a tag bit. Working out how
one slot decodes does not help with another.

## Programs as records, and learned patterns

`Generate/Executed` stores programs as records that a handler executes. The Program form's own encoding is not used
then. This happens when the build asks for an instruction set with `--instruction-set chosen` or limits the opcode set.
The limits are `--withhold` and the `withheld` and `widest` keys under `[engine.opcode-set]`. A limit also fixes the
Program form as `packed-bytes` unless the build has already fixed one.

`ExecutedRecords` decides which programs run as records and where each value sits in a record. Each operation kind is an
`ExecutedKind` with one or more bodies (`level-bodies`). Each body reads its record's fields in an order of its own.
`LearnedPatterns` learns frequent runs of operations from the executed programs and gives each one a kind of its own
(`fusion-positions`). A withheld effect gets no handler. A program that uses one is not stored as records. [Instruction
sets and fusion](instruction-sets.md) describes the record format, the dispatch and how patterns are learned.

## Keys, image readings and name binding

`Generate/Emit/Keys` ties the engine's values to the artifact it ships in. No reading ends in a comparison. Each gives a
number (`ImageSite.Yields`) that other code needs. Looks at the process, parser tricks and the value of the run are
readings like those of the file. `EngineImageBinder` masks the program's constants with them. [Every value is used
again](protections.md#every-value-is-used-again) shows the whole chain.

- `KeyWords` and `KeyWord` are values the engine derives from its recovered seed and keeps in Store locations. Each is
  paired with the value the compiler expects. The compiler writes programs against the expected values. A wrong seed
  gives wrong words and the programs go wrong.
- `ImageSlices` gives routines a reading of their own (`SliceSite`). Each reads a different part of the bodies and the
  metadata. `EngineImageBinder` masks the program's constants with what the readings return. It starts with constants
  the program only computes with. `SteeringValues` finds them by following where each one goes. It leaves out numbers
  that only pick a path because a wrong one changes no result. A changed assembly then gives wrong results and the
  engine keeps running. When few routines have such a constant (`ImageReading.Enough`), constants that steer the engine
  are masked too.
- `CodeReadings` hashes the IL the runtime returns for running methods. `FactReadings` uses row numbers, signatures and
  constants as the runtime reports them. `RuntimeFactReadings` asks for one fact at a time. `PositionReadings` asks
  where in a routine the runtime says it is. `MetadataReadings` and `ResourceReadings` start from pointers the runtime
  returns.
- `ImageReading` has one entry for each way of reading and assigns them in a random order. Every way is used once before
  any is used again. To add a way, write its site and add an entry.
- `PointerReadings`, `ImageWayReadings`, `CompiledReadings` and `HeardReadings` are only in a build with
  `--strict-binding`. They rely on one release of the runtime or on one system.
- `ReadingForm` picks how one reading is written: its hash (`HashForm`), how its number is kept (`KeepForm`) and how it
  calls the runtime (`CallForm`). `MethodCopies` gives each reading its own copy of the methods it calls.
- `WatchReadings` looks at the process in a build with `--anti-debug` or `--instrumentation silent`. `RuntimeWatch`
  mixes what it finds into the hash of the reading. That is zero where nobody interferes. `CompilerWatch` does the same
  for the native side of the runtime. `BreakpointWatch` does it for the breakpoints of the processor and also takes them
  on Linux. Only a strict build uses these two. `RunWordProof` checks the random value of the run the same way in every
  build that reads its image.
- What the looks need from the system is in the `Linux` and `Windows` folders of `CyutieVM.Runtime`, behind
  `OperatingSystem.IsWindows()`. `ProcessMaps` lists the memory of the process and `ProcessMemory` reads it. A strict
  build decides the system at build time (`SystemBranches`) and leaves the other one out. Nobody can change the answer
  while the program runs.
- `WrittenCode` compares the compiled code between looks. `SeenHeap` knows what the runtime itself may change in one
  heap. What the system remembers about writes in between comes from `CodeFile` on Linux and `SharedPages` on Windows.
- `LateNumbers` has some routines work their numbers out each time they run. The numbers come from a reading and from
  looks made at that moment. One of these numbers combines what every look found when the program started. It is in
  every strict build and every build that looks at the process. It does not depend on the system.
- `KeptNumbers` drops what the readings of such a build keep. It does so before the program waits in one of
  `RestingCalls` and from time to time while it works. A slow reading is kept under the number of a quick one.
  `HeldNumber` keeps a number masked in its local until an instruction needs it.
- `EngineLiveMasks` masks locals of the engine with words of the image from where a value is made to every use.
  `LiveTable` gives the word again by another route. `ImageAnchors` finds the image from addresses the runtime returns.
  They differ in every run. Routines that run often mask only a few values because each lookup costs time in every step.
- `OfferReadings` takes values out of the [parser tricks](protections.md#parser-tricks). A trick offers the signature of
  a row, bytes of the metadata, the code of a method or what a method returns. `RuntimeFacts` asks the runtime for it.
  Every trick is read before any is read twice.
- `ImageFold` hashes everything from the .NET header to the end of the metadata. Some of the readings add the hash. The
  image writer fills its slots last because it covers every other slot.
- `NameFold` hashes the artifact's string heap and refuses a run whose names differ from the ones written. The names
  come from the watermark. Only a build without `ImageReading` has it. `ImageFold` covers the heap in any other.
- `StagedKeyBytes` and `LockedPrograms` keep the numbers of password guarded programs locked under the secret.

## The host boundary

Virtualised code reaches .NET through host calls. The Boundary form decides how they are named and grouped
(`Generate/Providers/Boundary`). `Generate/Emit/Host` writes the .NET method on the other side of each call.

- `HostCallee` writes that method for a call to a .NET member the program uses. `CrossedHostCallees` records how many
  were written and why any were not.
- `HostHandles` keeps host objects in a table and gives the program a number for each one. The program never has a
  reference.
- `HostServices` writes it for a service the engine provides itself.
- `AlgorithmClones` clones the written algorithms the artifact keeps. `CloneSweep` removes the members of those clones
  that nothing calls.

The cryptography is the only code cloned from the written runtime. Varying it between builds would only
weaken it. Everything else in the engine is generated.

## Limiting or fixing forms

The limits a build sets are an `EngineEnvelope` (`Compile/Options/EngineEnvelope.cs`). `KnobMeaning`
(`Compile/Options/KnobMeaning.cs`) translates the bench engine's options for the generated engine.

| Control | What it does |
|---|---|
| `[engine] permitted-forms` | A table from requirement name to the form names a build may use. At least two must be left for each requirement unless one is fixed. |
| `--withhold NAME,...` | Withholds effects from the instruction set (`engine.opcode-set.withheld`). A withheld effect gets no handler. |
| `--engine-forms FILE` | Uses a description from a file instead of picking one. A build run with `CYUTIEVM_ENGINE_DESCRIPTION` set and `--dump-program` writes such a file. It must contain exactly one description. |

A supplied description still goes through `FormComposer.Check`. A fixed form that the envelope does not permit or the
engine does not support is refused.

## Working on the generated engine

- `CyutieVM --drive-engine --mark <id> --nonce <hex>` generates one engine, writes it into an assembly, loads it and
  runs its entry (`Generate/Drive/EngineRunner.cs`). It does not protect a program.
- `CYUTIEVM_ENGINE_PLACEMENT` with `--dump-program` writes where the chosen Store form put every value.
- `ArtifactFingerprint` (`Generate/Fingerprint`) compares two artifacts structurally without running either.

## Where to look

Paths are relative to `CyutieVM.Core`.

| Topic | Where to look |
|---|---|
| How the engine is chosen and passed to lowering | `Generate/Forms/TargetEngine.cs`, `DescriptionEngineAdapter.cs` |
| The requirements and which ones a module needs | `Generate/Requirements/Requirement.cs`, `RequirementSet.cs`, `ModuleFacts.cs` |
| The order forms are picked in | `Generate/Forms/FormDependencies.cs` |
| Picking and checking forms | `Generate/Forms/FormComposer.cs`, `FormCatalog.cs` (`FormCatalog.Providers`) |
| The forms themselves (each has a `Name` constant) | `Generate/Providers/<Requirement>/` |
| Methods lifted to engine-neutral programs | `Generate/Lift`, `Generate/Meaning/MeaningEffect.cs` |
| Checking the programs still fit after lowering | `Compile/WholeProgramCompiler.Stub.cs` (`GenerateEngine`) |
| Writing the engine and its programs | `Generate/Emit/EngineEmitter.cs`, `ProgramDriver*.cs` |
| Storing programs as records and learned patterns | `Generate/Executed` |
| Keys, image readings, name binding | `Generate/Emit/Keys` |
| The host boundary | `Generate/Emit/Host`, `Generate/Providers/Boundary` |
| Limiting or fixing forms | `Compile/Options/EngineEnvelope.cs`, `Compile/Options/KnobMeaning.cs`, `--withhold`, `--engine-forms`, `permitted-forms` |
