# The bench engine

The bench engine is the second backend. `--engine bench` selects it. It compiles each method to bytecode for an
instruction set chosen for the build and packs the bytecode into an encrypted blob. A runtime written in C#
(`CyutieVM.Runtime`) is cloned into the protected assembly to run it.

It is a conventional virtual machine design and the easier of the two backends to follow. It is also the one where a
refused method can be rewritten as untyped IL. Read [CIL to IR](cil-to-ir.md) first: this page starts from the per-block
e-graphs that page ends with.

## The pipeline

```mermaid
flowchart TB
    subgraph PerMethod ["Each method"]
        direction TB
        CC[Calling convention] --> FL[Frame layout]
        FL --> LB[Lower and saturate<br/>each block]
        LB --> RA[Global register<br/>allocation]
        RA --> CG[CfgCodeGenerator<br/>extract, schedule,<br/>resolve phis, emit]
    end

    subgraph Whole ["Whole program"]
        direction TB
        LK[ProgramLinker<br/>resolve fixups] --> RC[RegionChain<br/>key chaining]
        RC --> PC[ProgramContainer<br/>slot and dispatch encoding]
        PC --> EN[Encrypt each region]
        EN --> BL[Blob<br/>seeded layout]
    end

    subgraph Inject ["Into the module"]
        direction TB
        RI[RuntimeInjector<br/>clone what the blob uses] --> SB[ShapeBuilder<br/>write the dispatch loops]
        SB --> SH[Shaping]
    end

    PerMethod --> Whole --> Inject
```

## The instruction set

The runtime knows 22 opcodes (`CyutieVM.Runtime/Vm/Opcode.cs`). The machine's own set uses eleven of them: `Add` (which
is also the move into a cleared register), `And`, `Not`, `LeftShift`, `RightShift`, two conditional jumps, `Syscall`,
`Move`, `Complement` and `Negate`. Everything else can be built from these. A build can use only them.

| Source | What a build gets | Option |
|---|---|---|
| Machine | The fixed set of eleven. | `--instruction-set machine` (default) |
| Chosen | Between 8 and 32 encodings picked by the seed out of lists of bitwise, arithmetic, trapping and moving terms. Each has its own opcode number. | `--instruction-set chosen` |

`InstructionSetSelector` (`Select/Sets`) picks the set and `SetEncoder` encodes it. Depth and per-method placement
always use one chosen set per level. [Instruction sets and fusion](instruction-sets.md) describes how a set is picked,
how a program is written in it and how frequent runs are fused into new opcodes.

An instruction is an opcode, a destination operand and an optional source operand. An operand is a register, an
immediate, a memory reference (base register plus offset), a jump target or a host call index.

```mermaid
flowchart LR
    I[Instruction] --> OP[Opcode<br/>number picked per build]
    I --> D[Destination]
    I --> S[Source, optional]
    D --> K{Operand kind}
    S --> K
    K --> R[Register]
    K --> IM[Immediate<br/>possibly encoded]
    K --> MEM["Memory<br/>[base + offset]"]
    K --> T[Target]
    K --> SC[Host call index]
```

## Compiling a method

The steps run in this order in `Compiler.CompileMethodViaCfg` (`Compile/Compiler.cs`).

1. Calling convention. `CallConventionSelector` picks a convention from the seed. `ConventionPlanner` merges methods
   that can be reached through the same dynamic call into one class. They have to agree on how arguments are passed. The
   other methods get conventions of their own.
2. Frame layout. `FrameLayoutPlanner` (`Compile/Layout`) places locals and spill slots before any block is
   lowered.
3. Lowering. Each block is lowered into its own e-graph and saturated. See [CIL to IR](cil-to-ir.md).
4. Register allocation. `GlobalRegisterAllocator` (`Select/Registers`) computes liveness over the whole control flow
   graph and gives each value a register or a frame slot. The register file has 64 registers. `RegisterLayout` picks per
   build which ones are reserved and how their values are encoded.
5. Code generation. `CfgCodeGenerator` (`Select/Instructions`) extracts each block's program from its e-graph and
   schedules it. Effects stay in order and a comparison is next to its jump. It then turns phis into parallel copies
   (`Select/Phi`), reads each block's terminator (`Select/Lowering/Terminators`) and writes the instructions. Calls and
   jumps to places not yet known are left as fixups.

## Linking and the blob

```mermaid
flowchart LR
    M1[Method 1 code] --> L[ProgramLinker]
    M2[Method 2 code] --> L
    M3[Method n code] --> L
    L --> R[Regions]
    R --> RC{RegionChain}
    RC -->|chained| K1[key from the<br/>previous region]
    RC -->|reset| K2[key of its own]
    K1 --> E[RollingBlockEncryption]
    K2 --> E
    E --> B["Blob<br/>header order, byte order,<br/>constants first or last,<br/>masked constant pool"]
```

`ProgramLinker` concatenates the methods and resolves the fixups. The program is split into regions. `RegionChain`
decides for each one whether its key follows from the region before it or starts fresh. `ProgramContainer` rewrites the
instruction stream with `SlotSubstitutionEncoder`. A protected build also uses `KeyedDispatchEncoder`. Then each region
is encrypted with `RollingBlockEncryption`. `BlobLayout.FromSeed` decides the order of the header fields, the byte order
and whether the constants or the regions come first.

`--regions-in-the-clear` leaves the regions unencrypted. Use it to debug the compiler. `--metamorphic` re-encrypts a
region under a fresh key after it has been read.

## The runtime

`CyutieVM.Runtime` is ordinary C# whose namespace is `CyutieVM.Core.Vm`. `RuntimeInjector` clones the parts the blob
uses into the protected module. A program that never raises a fault does not get the fault machinery.

There is no interpreter loop written in C#. The loop that fetches and dispatches instructions is IL that `ShapeBuilder`
(`Compile/Builder`) writes for each build. The runtime only hosts it. Each loop is called a shape. A shape dispatches in
one of six ways.

| Dispatch | How an opcode reaches its handler |
|---|---|
| Table | one jump table |
| Chain | a chain of comparisons |
| Tree | a tree of tests over the index's bits |
| Halves | one comparison and a table of half the size |
| Walk | a chain walked in an order of its own |
| Fold | the lowest bit and a table for each half |

`--variant N` writes up to 64 shapes and spreads the program's regions across them. Neighbouring regions run through
different dispatch loops. `ShapeTransformer` reorders each shape's blocks and locals from the seed.

```mermaid
sequenceDiagram
    autonumber
    participant Stub as Stub entry
    participant Host as ShapeHost
    participant Mat as Materialiser
    participant Shape as Shape loop (IL)
    participant Port as Port
    Stub->>Host: Start
    Host->>Host: recover the seed from key material
    Host->>Host: build layouts and dispatch tables from the seed
    Host->>Mat: enter region 0
    Mat->>Mat: decrypt region into the image
    Mat-->>Shape: run from pc
    loop each instruction
        Shape->>Shape: fetch, resolve opcode, dispatch
        opt host call
            Shape->>Port: Syscall(index)
            Port-->>Shape: result in a register
        end
    end
    Shape-->>Host: control left the region
    Host->>Mat: enter the next region
```

When it starts, `ShapeHost` recovers the seed from the key material stored in the assembly (`SeedRecovery`). It builds
the memory map, register layout, lane layout and keyed dispatch tables from it the same way the compiler did.
`Materialiser` decrypts one region at a time into the image when it is first entered.

## Host calls

A virtualised method calls .NET through `Syscall`. Its operand is an index into a table. `ExternalResolver`
(`Compile/Calls`) gives each framework member the program calls an index. `Port` binds the index to a delegate that
reads the arguments from registers, converts them to host values, makes the call and writes the result back. Host
objects are kept in a handle table. The program only ever has a number for each one.

The runtime also provides services the program calls the same way: floating point arithmetic, type tests and boxing,
text as runs of cells, once-only type initialisers, synthesised exceptions and the key derivation for password guarded
regions.

## Depth on the bench engine

The bench engine builds depth differently from the generated engine. `InnerInterpreter` and `InterpreterFamily`
(`Compile/Depth`) compile an interpreter into bytecode. The runtime's `DepthStack`, `DepthHost` and `DepthWrapper` run
the program on that inner interpreter. The inner one runs on the outer one. See [Protections](protections.md#depth) for
what depth costs.

## Refused methods

The bench engine accepts untyped bodies. `UntypedFallbackWriter` (`Compile/Fallbacks`) can rewrite a refused method as
untyped IL. Every value becomes a 64-bit word and nothing of the original types is left to read. A method with exception
handlers or a signature that cannot be represented that way keeps its original IL. The build report lists which methods
were rewritten and why the others were not.
