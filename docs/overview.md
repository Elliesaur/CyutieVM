# Overview

This page describes how CyutieVM is put together and defines the words the other pages use. Read it first.

| Page | Read it for |
|---|---|
| [Using CyutieVM](usage.md) | Running the tool, the options, the config file and the API. |
| [CIL to IR](cil-to-ir.md) | How a module is rewritten and each method is lifted and hardened. |
| [The generated engine](generated-engine.md) | How the default backend designs an engine and writes it as IL. |
| [The bench engine](bench-engine.md) | How the second backend compiles to an instruction set and a written runtime. |
| [Protecting Calc one layer at a time](walkthrough.md) | One six-instruction method protected a layer at a time. Shows the decompiled result of each build. |
| [How fast and how safe each form is](forms.md) | The speed and the security of every form in one table. |
| [Instruction sets and fusion](instruction-sets.md) | Which paths interpret an instruction set, how each set is encoded and how fusion works. |
| [Protections](protections.md) | Module shaping, depth, password guarded code, anti-debug and integrity. |
| [Limitations](limitations.md) | What is not supported and what behaves differently after protection. |

## The idea in one picture

The compiler does most of the work and the engine it writes stays simple. Whatever can be decided at build time is. A
seed makes the choices. Two builds have different engines.

```mermaid
flowchart TB
    subgraph Build ["Build time (the compiler)"]
        direction LR
        IN[Input assembly] --> FE[Front end<br/>normalise the module]
        FE --> IR[Lift each method<br/>into an e-graph]
        IR --> HD[Harden and<br/>extract]
        HD --> BE{Backend}
        BE -->|default| GEN[Generated engine<br/>pick forms, write IL]
        BE -->|--engine bench| BEN[Bench engine<br/>bytecode + runtime]
        GEN --> SH[Shape the module<br/>erase, dissolve, rename,<br/>diversify, shuffle, bind]
        BEN --> SH
    end

    subgraph Run ["Run time (the protected assembly)"]
        direction LR
        STUB[Stub entry] --> SEED[Recover the seed<br/>from stored material]
        SEED --> LOOP[Engine reads and runs<br/>the program]
        LOOP <-->|host calls| NET[.NET framework]
    end

    SH --> OUT[Protected assembly] --> STUB
```

## The rule the code is organised around

Both backends read the same IR. A protection that changes what code computes rewrites that IR. Mixed boolean arithmetic
and keyed comparisons are examples. It is written once and works with either backend. A protection that changes how the
module describes itself runs over the finished module, after the backend. It changes names, member order or which types
exist.

```mermaid
flowchart LR
    subgraph WhatItComputes [Changes what code computes]
        P1[Hardening in the e-graph]
        P2[Copies of loops, paths and<br/>branch hardening before lifting]
    end
    subgraph HowItIsHeld [Changes how one engine holds it]
        B1[Forms of the generated engine]
        B2[Instruction set and blob<br/>of the bench engine]
    end
    subgraph HowItLooks [Changes how the module looks]
        S1[Erasure, dissolution, naming,<br/>diversification, shuffling, integrity]
    end
    WhatItComputes --> HowItIsHeld --> HowItLooks
```

## One build, start to finish

`WholeProgramCompiler.Protect` is the single entry point. It compiles the whole module at once. A method's layout
depends on every other method it calls and on the static fields they share.

```mermaid
sequenceDiagram
    autonumber
    participant C as Caller
    participant W as WholeProgramCompiler
    participant F as Front end
    participant T as Target engine
    participant M as Method compiler
    participant E as Emitter
    participant S as Shaping
    C->>W: Protect(module)
    W->>W: refuse unsupported targets and options
    W->>F: early rewrites, anti-debug, main rewrites
    F-->>W: normalised module
    W->>W: copy loops and stretches of the program
    W->>T: choose the engine (forms picked by the seed)
    T-->>W: geometry and prices for lowering
    loop until every static has one home
        W->>M: compile each method on worker threads
        M-->>W: one program per method, or a refusal
    end
    W->>E: write the engine and its programs
    E-->>W: engine types, entries, key material
    W->>S: run the protection plan over the module
    S-->>W: shaped module
    W-->>C: ProtectionResult (module, report, diagnostics)
```

The loop in the middle can run more than once. Methods are compiled in parallel by `MethodScheduler`. The whole module
is compiled again when something learned late changes an earlier decision. An example is a static field that turns out
to be shared between a virtualised method and one that stays managed. The report line `compiles : 2 whole, 2 passes`
counts these.

## Words used in these docs

| Word | Meaning |
|---|---|
| Front end | The rewrites applied to the whole module before any method is compiled. |
| Lowering | Turning one block of CIL into nodes of that block's e-graph. |
| e-graph | A graph of equal expressions. One class holds every form of a value that rewrites have proved equal. |
| Extraction | Choosing one node from each class to get a single program back. |
| Hardening | Adding equal but harder forms to the e-graph and extracting those. |
| Engine | The virtual machine in the protected assembly that runs the programs. |
| Generated engine | The default backend. An engine written as IL from forms picked for this build. |
| Bench engine | The second backend. Bytecode run by a runtime cloned from `CyutieVM.Runtime`. |
| Requirement | One job the generated engine must do. Storing values and raising faults are two of them. |
| Form | One way of doing a requirement. Each requirement has three or more. |
| Seed | The 64-bit number that decides every random choice of a build. It comes from the key schedule. |
| Mark | The licensee identifier and build nonce the key schedule starts from. |
| Host call | A call from virtualised code out to .NET. |
| Refusal | A method the compiler cannot virtualise and the reason why. It stays as CLR code. That is ordinary .NET IL. |
| Level | One engine in a stack of engines built by `--depth`. Level 0 is the outermost. |

## Where things live

| Folder | What it holds |
|---|---|
| `CyutieVM` | The command line tool. |
| `CyutieVM.Core/Front` | The module rewrites and their order (`Rewriting`), CIL reading, control flow, SSA, generics, collections, arrays, structs, strings, reflection and anti-debug injection. |
| `CyutieVM.Core/Passes` | Optimisation passes and analyses over control flow and SSA. |
| `CyutieVM.Core/Select/Lowering` | Lowering CIL into the e-graph (`BlockLowerer`, `LiftCore`, the lowering rules). |
| `CyutieVM.Core/EGraph` | The e-graph, its algebraic rules and extraction. |
| `CyutieVM.Core/Protection` | Mixed boolean arithmetic, encodings and the protection registry and plan. |
| `CyutieVM.Core/Select` | The bench engine's code generation: instruction sets, registers, phis, fixups. |
| `CyutieVM.Core/Generate` | The generated engine: requirements, forms, providers, the meaning lift and IL emission. |
| `CyutieVM.Core/Compile` | The driver, scheduling, layout, calls, exceptions, statics, fallbacks, injection, shaping, depth and config. |
| `CyutieVM.Core/Crypto` | The key schedule, the seeded random source, the watermark and licences. |
| `CyutieVM.Runtime` | The bench engine's runtime. It is cloned into protected assemblies. Its namespace is `CyutieVM.Core.Vm`. |
| `CyutieVM.Tests` | Unit tests. |

## Why every build differs

The key schedule is built from a mark (the licensee identifier given by `--mark`, `anonymous` by default) and a build
secret. A new build takes a fresh random 16-byte nonce. `--nonce` fixes it and makes the build reproducible. Every key
is derived with HKDF-SHA256. The seed is one of them.

```mermaid
flowchart LR
    MARK["Mark<br/>licensee + nonce"] --> BK[Build key<br/>HKDF]
    SECRET[Build secret] --> BK
    BK --> SEED["seed/v1"]
    BK --> EX["extract/v1<br/>per-site extraction"]
    BK --> SEL["select/v1<br/>per-site lowering"]
    BK --> EQ["eqmix/v1<br/>keyed comparisons"]
    BK --> ENC["encode/v1<br/>constant encodings"]
    BK --> PATH["pathkey/v1, pathedge/v1<br/>path values"]
    SEED --> FORMS[Engine forms<br/>and their parameters]
    SEED --> NAMES[Names and<br/>member order]
    SEED --> LAYOUT[Memory map, masks,<br/>opcode numbers]
```

The protected assembly contains the mark and the masked key material it needs. It recovers the seed when it starts. The
mark is part of that material. Changing it changes every key the engine recovers. The numbers in your program are tied
to the rest of the assembly. What the engine reads from the file and finds in the process masks them.
[Protections](protections.md#every-value-is-used-again) follows such a value from the first look to your own encryption.

A report-only run (no `-o`) uses a fixed development schedule. Its output is the same every time.

## What stays visible

A virtualised program still has to call .NET to print, allocate strings or read files. Each of those calls leaves the
engine through a host call that an analyst can watch. The build report counts host calls and shows how they are
resolved. Methods the compiler refused are listed with their reasons. With the default engine they keep their original
IL under a new name. Check that list for anything you meant to hide.
