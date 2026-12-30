# The engine compiler

The engine compiler is the half of CyutieVM that takes the hardened IR from [CIL to IR](cil-to-ir.md) and turns it into
an engine and the programs that run on it. There are two backends. `--engine` chooses between them. Each has its own
page:

- [The generated engine](generated-engine.md), the default,
- [The bench engine](bench-engine.md).

[Instruction sets and fusion](instruction-sets.md) compares how the two backends decide and encode their
instructions.

## Choosing a backend

```mermaid
flowchart TD
    IR[Hardened IR<br/>one program per method] --> Q{"--engine"}
    Q -->|"generated (default)"| G[An engine written as IL<br/>for this build]
    Q -->|bench| B[Bytecode and<br/>a cloned runtime]
    G --> R1[Refused methods keep<br/>their original IL]
    B --> R2[Refused methods may be<br/>rewritten as untyped IL]
    R1 --> M[Module shaping]
    R2 --> M
    M --> OUT[Protected assembly]
```

Both backends read the same IR. Every hardening applied to it reaches both. They differ in what an analyst finds in the
protected assembly and in what they support.

| | Generated engine | Bench engine |
|---|---|---|
| Option | `--engine generated` (default) | `--engine bench` |
| What ships | An engine whose types, storage, control flow and calling protocol are picked for this build and written as IL. | A runtime cloned from `CyutieVM.Runtime`, dispatch loops written as IL for this build and an encrypted blob of bytecode. |
| What varies per build | The form chosen for each requirement and its parameters, the program encoding, names and layout. | The instruction set and opcode numbers, register layout, calling conventions, blob layout, keys, dispatch loops, names and layout. |
| Refused methods | Keep their original IL under a new name. | Rewritten as untyped IL where the method has no handlers and a representable signature. Original IL otherwise. |
| Depth | Each level's output is read back in and protected again (`LevelChain`). | An interpreter compiled to bytecode is stacked inside the outer one. |
| `--variant N` | Stretches of each program are assigned to N slots. Each is decoded with its own values. | N dispatch loops. The program's regions are spread across them. |
| Code | `CyutieVM.Core/Generate` | `CyutieVM.Core/Select`, `CyutieVM.Core/Compile/Builder`, `CyutieVM.Runtime` |

Use the default unless you have a reason not to. The generated engine has no fixed interpreter. Work done on one build
does not carry over to the next. The bench engine is easier to follow when you are working on the compiler. It is also
the one to use if refused methods must not keep readable IL and they qualify for the untyped rewrite.

## What both backends share

Both are reached through `ITargetEngine`. `TargetEngine.For` (`Generate/Forms/TargetEngine.cs`) chooses one per build.
The rest of the compiler asks it for its geometry, its price table and what it accepts. It does not need to know which
engine it is.

```mermaid
classDiagram
    class ITargetEngine {
        geometry
        price table
        what it accepts
    }
    class DescriptionEngineAdapter {
        generated engine
    }
    class RuntimeEngineAdapter {
        bench engine
    }
    ITargetEngine <|.. DescriptionEngineAdapter
    ITargetEngine <|.. RuntimeEngineAdapter
    class TargetEngine {
        +For(options, module) ITargetEngine
    }
    TargetEngine ..> ITargetEngine : chooses
```

The engine is chosen before any method is lowered because lowering needs to know where values are kept and what each
operation costs on that engine. The module goes through the same [protection plan](protections.md#the-protection-plan)
whichever backend wrote it.
