# CIL to IR

This page follows a module from the input assembly to one hardened program per method. The two backends take over from
there. It assumes the words defined in the [overview](overview.md).

There are two halves. The front end rewrites the whole module once until every body contains only shapes the compiler
understands. Then each method goes through control flow, SSA, optimisation and lowering into per-block e-graphs. The
graphs are hardened and extracted.

```mermaid
flowchart TB
    subgraph Module ["Whole module, once"]
        direction TB
        A1[Early rewrites<br/>framework members, locks,<br/>formatting, string runs] --> A2[Anti-debug injection]
        A2 --> A3[Main rewrites<br/>spans, arrays, generics,<br/>structs, enumerators, boxes]
        A3 --> A4[Normalisation<br/>delegates, text, reflection,<br/>stack spills, host objects]
        A4 --> A5[Depth assignment, copies of<br/>loops and paths, branch hardening]
        A5 --> A6[State machines, fault and<br/>finally rewrites, trampolines]
        A6 --> A7[Engine chosen,<br/>static initializer guards]
    end

    subgraph Method ["Each method, in parallel"]
        direction TB
        B1[Control flow graph<br/>Echo] --> B2[SSA]
        B2 --> B3[Optimisation passes]
        B3 --> B4[Lower each block<br/>into its own e-graph]
        B4 --> B5[Saturate with<br/>algebraic rules]
        B5 --> B6[Harden<br/>MBA, keyed comparisons]
        B6 --> B7[Extract one form<br/>per value, per site]
    end

    Module --> Method --> OUT[One program per method<br/>for the chosen backend]
```

## The front end

The front end runs in `WholeProgramCompiler.Compile` before any method body is lifted. A rewrite must keep the program's
behaviour exactly. A mistake here is not caught later. `InputPipeline` (`Front/Rewriting`) has the rewrites as four
ordered lists: `Early`, `Main`, `Normalize` and `Handlers`. Its comments say where the order matters.

`ProgramCopier` writes the copies of [loops and paths](protections.md#loops-and-paths) after `Normalize`. The rewrites
before it reason about where a local gets its value. A copy would give the local a second source.

| Order | Rewrite | What it does | Where |
|---|---|---|---|
| 1 | Framework members (`Early`) | Replaces framework members the engine can handle itself with routines of the module's own: enum parsing and member lists, span overloads, array and list members, `MemberwiseClone`, `out` arguments, locks, `string.Format`, `string.Concat` and interpolated strings. | `Front/Cil` |
| 2 | String runs (`Early`) | Turns strings the program reads character by character into character runs. Reading a length or a character is then an instruction and no call into .NET. `--no-string-runs` turns it off. | `Front/Text` |
| 3 | Anti-debug | Injects the readers asked for with `--anti-debug` where the program has a number they can change. Sets the traps as well. This is ahead of the remaining rewrites. The readers are compiled like the rest of the program. | `Front/AntiDebug` |
| 4 | Spans and arrays (`Main`) | Makes the program's spans views over arrays, turns a method that tail calls itself into a loop and settles which arrays of objects the host keeps. | `Front/Cil`, `Front/Arrays` |
| 5 | Generics (`Main`) | Clones generic types and specialises generic methods once per instantiation. Every body then has concrete types. Replaces the framework's collections over the program's types with the compiler's own. Static members an interface declares become the concrete type's. | `Front/Generics`, `Front/Collections` |
| 6 | Struct and delegate shapes (`Main`) | Splits interface calls between the program's classes and the host's. Rewrites struct returns, delegates over struct methods, enumerators, boxes and `out` calls into forms the lowering handles. | `Front/Cil` |
| 7 | Names, delegates and text (`Normalize`) | Resolves type lookups by name and `Activator` calls at build time. Writes combined delegates as chains and lowers interpolations left in generic bodies. Adds the digit, array copy and array literal routines the program needs. | `Front/Cil`, `Front/Text`, `Front/Arrays` |
| 8 | Stack and handler shapes (`Normalize`) | Spills values that live on the stack across a handler or a merge. Rewrites `rethrow`, filters and `typeof` passed to the framework. | `Front/Cil` |
| 9 | Host objects (`Normalize`) | Decides which classes' objects get a holder .NET can keep and which fields and delegates belong to the host. | `Front/Cil` |
| 10 | Depth assignment | Decides which methods run at which level when `--depth` or `--deepen` is given. | `Compile/Depth` |
| 11 | Copies | Writes the copies of the `loops` and `paths` protections. | `Compile/Shaping/Blocks` |
| 12 | Branch hardening | Adds the opaque branches of the `branch` protection. They are compiled like any other branch. | `Compile/Shaping/Blocks` |
| 13 | State machines | Gives async and iterator state machines a resumption the engine can enter. | `Front/Cil` |
| 14 | Fault and finally (`Handlers`) | Rewrites fault clauses as finally clauses with a flag. Moves arguments a finally shares with its try into locals. | `Front/Cil` |
| 15 | Trampolines | Adds an entry for every method that code outside the engine must still be able to call. | `Front/Cil` |
| 16 | Static initializers | Rewrites each place that would trigger a `.cctor` to run it lazily on first touch like the CLR does. One cell guards it. | `Compile/Statics` |

Two kinds of reshaping happen later, during lowering. Structs are split into their fields as each block is lowered
(`Front/Structs`). Reflection over the program's own types is lowered to type identities at each call site
(`Front/Reflection`).

Steps 15 and 16 depend on which methods end up virtualised. That is only known after compiling. The driver compiles the
whole module and checks whether any static field is used by both a virtualised and a managed method. It compiles again
with that field's home fixed until nothing changes.

## Control flow and SSA

Each method is read by Echo into blocks and edges (`Front/Cil/EchoCfg`, `Front/ControlFlow`). `SsaBuilder` (`Front/Ssa`)
then gives every local and stack slot a single definition. There are phis where control flow joins. A local whose
address is taken stays in memory and is kept out of SSA. A pointer to it can write it from anywhere.

```mermaid
flowchart LR
    B0["entry<br/>x1 = arg0"] --> B1{"x1 > 0"}
    B1 -->|yes| B2["x2 = x1 - 1"]
    B1 -->|no| B3["x3 = 0"]
    B2 --> B4["x4 = phi(x2, x3)<br/>return x4"]
    B3 --> B4
```

## Optimisation passes

`PassManager` (`Passes`) runs two pipelines over the SSA form.

| Pipeline | Passes | Runs |
|---|---|---|
| Optimisation | `Sccp` (constant propagation), `JumpThreading`, `Dce`, `DeadStoreElimination` | to a fixpoint (at most 8 rounds) |
| Conversion | `IfConversion` | once after the fixpoint |

`IfConversion` turns small diamonds into selects. It expands code. An expanding pass inside a fixpoint never converges.
It therefore runs once in its own pipeline. The analyses `TaintAnalysis` and `ValueNatureFlow` work out which
comparisons depend on program input. The hardening below takes those first.

## Lowering into the e-graph

Every block gets its own e-graph. `BlockLowerer` (`Select/Lowering`) walks the block's instructions. It handles calls,
branches, fields and structs itself and passes everything else to `LoweringRuleRegistry`. The registry has the rules for
arithmetic, bitwise, constant, conversion, local, array and type test instructions. A rule calls `LiftCore` to add
nodes. A value that comes from another block enters as a `BlockInput` leaf.

```mermaid
sequenceDiagram
    participant BL as BlockLowerer
    participant RR as LoweringRuleRegistry
    participant LC as LiftCore
    participant EG as Block e-graph
    BL->>RR: next instruction (sub)
    RR->>RR: two rules claim sub, pick one for this site
    RR->>LC: SubViaComplementRule
    LC->>EG: Add(a, Add(Not(b), 1))
    EG-->>LC: class id
    LC-->>BL: class id pushed on the stack
```

Some instructions have more than one rule. `sub` can be lowered directly or as `a + (~b + 1)`. The key schedule chooses
the rule per site. The same instruction lowers differently at different places.

### Nodes and effects

A node is an operator, its child classes, a constant and a small auxiliary value. Nodes are hash-consed. Adding the same
node twice returns the same class.

Calls, loads, stores, host calls, returns and raises take an `Effect` node as their last child. Each one becomes the new
effect. That chain fixes their order and no rewrite rule touches it. A rewrite can never swap two side effects.

```mermaid
flowchart BT
    E0((Effect 0)) --> L1["Load [p]"]
    L1 --> C1["Call Console.WriteLine"]
    C1 --> S1["Store [q]"]
    S1 --> R1[Return]
    X[Add x y] --> C1
    K[Const 7] --> S1
```

If no rule can lower an instruction, `BlockLowerer` throws `UnsupportedIlException`. The method is demoted and the rest
of the module is compiled again without it. The build report names it with the reason. See [what happens to a refused
method](#what-happens-to-a-refused-method).

## Saturation

`Compiler.Saturate` applies the algebraic rules in `EGraph/Rules` to each block's e-graph. Every rule adds a form to a
class with `Union`. Nothing is ever removed.

| Family | Rules |
|---|---|
| Arithmetic | `ConstFoldRule`, `AddZeroRule`, `SubSelfRule`, `MulZeroRule`, `MulIdentityRule`, `MulToShiftRule` |
| Canonical order | `CommuteRule`, `ReassociateRule` |
| Bitwise | `AndSelfRule`, `AndZeroRule`, `OrSelfRule`, `OrZeroRule`, `XorSelfRule`, `XorZeroRule`, `DoubleNotRule` |
| Comparison and width | `CmpOrderSwapRule`, `CmpEqualCommuteRule`, `TruncateIdempotentRule` |

Saturation stops after 32 rounds. It also stops when a round adds no class or the graph would pass 4,096 nodes. Below
those limits the order the rules run in does not change the result.

```mermaid
flowchart LR
    subgraph C1 ["class: x * 2"]
        direction TB
        N1["Mul(x, 2)"]
        N2["Shl(x, 1)"]
        N3["Add(x, x)"]
    end
    subgraph C2 ["class: (x * 2) + 0"]
        direction TB
        N4["Add(c1, 0)"]
        N5["c1"]
    end
    C1 --> C2
```

## Hardening

Hardening adds harder forms of the same values and makes extraction pick them. It is on whenever a build writes output
(`-o`). `--no-harden` turns it off.

| Pass | What it adds | Default limit |
|---|---|---|
| `HashedEqualityPass` | Beside `x == C` it adds `f(x) == f(C)` for a keyed bijection `f`. The constant a comparison tests is then not in the program. Comparisons that depend on input are taken first. | 4 per method (`--hashed-equality-budget`) |
| `NarrowHardeningPass` | Identities over narrow values. | shares the MBA limit |
| `MbaHardeningPass` | Linear mixed boolean arithmetic. `LinearMbaEngine` solves it over Z/2^64. Off unless `--foldable linear-rewrites` is given. A simplifier can remove it without any key. | 32 per method (`--mba-budget`) |
| `ConstantEncoder` | Writes constants as an encoding that is undone at run time. Applied after the e-graph when the bench engine's code is emitted. The generated engine has the `engine constants` stage of `diversification` instead. | 6 per method (`--constant-budget`) |

The keyed nonlinear identities are not added here. They are applied to the generated engine's own operator sites during
shaping. See [Protections](protections.md).

On the generated engine, the `engine constants` stage writes a number as a remainder plus a key value the routine reads
when it starts. Every constant of the program's own is written that way. Then some of the engine's own numbers are
picked at random up to the same limit per routine. A key read costs a call each time the routine runs. A routine that
may run many times for each entry into the engine only reuses key values already read for the engine's own numbers. That
is any routine with an operation on a cycle of its program. It is also one in a program called from a cycle, from a
recursion or by a host call. Routines that run once for each entry take fresh reads. A method called once from `Main` is
one.

A class a hardening pass widened is marked as expanded. Extraction will not pick the original cheap form from an
expanded class if anything else in it is admissible. That would undo the expansion.

## Extraction

`Extractor` (`EGraph/Extraction`) picks one node from every class to get a single program back. It runs inside the
backend's code generation where register allocation can see the result.

| Policy | What it picks | Used when |
|---|---|---|
| `Cost` | The cheapest node under the target's cost model. | protection is off |
| `Hardening` | A node picked from the candidates costing at most 12 times the cheapest (`--hardening-budget`). | protection is on |

The choice for each site comes from `ExtractionDiversifier(SiteId(method, ordinal), variant)` in the key schedule. The
same source line compiles to different code at every site and in every build. The cost model comes from the chosen
engine. `EncodingCostModel` prices what the bench engine's instruction set can spell directly. The generated engine
supplies a price table from its forms.

```mermaid
flowchart LR
    CLASS["class for a + b<br/>Add(a,b): cost 1<br/>MBA form: cost 7<br/>Sub(a, Neg b): cost 2"] --> P{Policy}
    P -->|Cost| CHEAP["Add(a, b)"]
    P -->|"Hardening, budget 12"| DRAW["one of the three,<br/>picked per site"]
```

## What happens to a refused method

A method is refused before lowering if it was not selected or its body cannot be read into control flow and SSA. It is
refused during lowering if no rule can express one of its instructions. Either way it stays as CLR code. Calls between
it and virtualised code go through host calls.

```mermaid
flowchart TB
    M[Method] --> Q1{Readable into<br/>CFG and SSA?}
    Q1 -->|no| KEEP
    Q1 -->|yes| Q2{Every instruction<br/>lowered?}
    Q2 -->|yes| V[Virtualised]
    Q2 -->|no| KEEP[Kept as CLR code,<br/>listed in the report]
    KEEP --> Q3{Engine accepts<br/>untyped bodies?}
    Q3 -->|"generated engine (default)"| IL[Original IL under a new name]
    Q3 -->|bench engine| Q4{No handlers and<br/>a representable signature?}
    Q4 -->|yes| UN[Rewritten as untyped IL]
    Q4 -->|no| IL
```

The extracted program is what [the generated engine](generated-engine.md) or [the bench engine](bench-engine.md)
reads next.
