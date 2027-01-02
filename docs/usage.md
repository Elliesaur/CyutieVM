# Using CyutieVM

CyutieVM is a command line tool and a library. The tool is a thin layer over the library's `WholeProgramCompiler`. Both
do the same work.

## Installing

```
dotnet pack CyutieVM -c Release -o package
dotnet tool install --global CyutieVM --prerelease --source ./package
cyutievm --version
```

The examples below run the tool as `cyutievm`. Without installing it, use `dotnet
CyutieVM/bin/Release/net10.0/CyutieVM.dll` in its place.

The tool exits with 0 when it did what was asked and with 1 when the build was refused or an argument was wrong. A
refused build writes no assembly. `--verify-artifact` has [exit codes of its own](#licences).

## The two modes

```mermaid
flowchart LR
    IN[MyApp.dll] --> Q{"-o given?"}
    Q -->|no| REP["Report only<br/>what would be virtualised,<br/>why the rest is refused"]
    Q -->|yes| PROT["Protect<br/>write the assembly<br/>and print the build report"]
    REP --> NOTHING[Nothing written]
    PROT --> OUT[protected/MyApp.dll]
```

Start with a report-only run. It compiles everything and writes nothing. It prints how much of the assembly can be
virtualised and the reasons for anything that cannot.

```
$ cyutievm MyApp.dll
MyApp.dll
  methods with a body : 4
  virtualized         : 4 (100.0 per cent)
  fell back           : 0
  blob                : 4575 bytes
  ...
```

A number after the path lists that many refusal reasons (25 by default). `--why Type::Method,Type::Method` explains why
named methods were refused. `--explain-refusals` prints the cause chain behind each one.

Then protect it:

```
cyutievm MyApp.dll -o protected/MyApp.dll
cp MyApp.runtimeconfig.json protected/
```

The tool writes the assembly only. Copy `runtimeconfig.json`, `deps.json` and any dependencies next to it. Then run the
protected assembly and compare its output with the original's.

## Common options

| Option | Default | What it does |
|---|---|---|
| `-o PATH` | | Write the protected assembly. Without it, nothing is written. |
| `--engine generated\|bench` | `generated` | Choose the backend. See [the bench engine](bench-engine.md) and [engine-compiler.md](engine-compiler.md). |
| `--types A,B` | whole module | Virtualise only these types. |
| `--methods T.M,T.M` | whole module | Virtualise only these methods. Not together with `--types`. |
| `--mark ID` | `anonymous` | The licensee identifier recorded in the watermark and used by the key schedule. |
| `--nonce HEX` | random | Fix the build nonce. This makes the build reproducible. |
| `--protections NAME,...` | all | Run only these protections. `--list-protections` names them. See [Protections](protections.md). |
| `--without NAME,...` | none | Leave out these protections and run the others. `loops`, `paths`, `traps`, `branch` and `integrity` can each be left out alone. |
| `--rounds N` | 1 | Run the repeatable protections N times. |
| `--mislead` | off | Use convincing names that are all wrong. See [names](protections.md#names). |
| `--art` | off | Let the names form a picture. Bench engine only. See [names](protections.md#names). |
| `--depth D` | 0 | Run the engine inside D more engines. This is expensive. See [depth](protections.md#depth). |
| `--deepen T.M=L,...` | | Put named methods at a deeper level. |
| `--variant N` | 0 | Split the program across N variants. The generated engine decodes each with its own values. The bench engine runs each through its own dispatch loop. |
| `--strict-binding [linux\|windows]` | off | Bind the output to its file more strongly. It then runs on x64 of one system and one .NET version only. The default system is Linux. With `--anti-debug`, a program for Linux also has to be allowed to use `ptrace`. See [strict binding](protections.md#strict-binding). |
| `--no-compile-ahead` | on for programs | Do not compile the engine on up to four background threads while the program starts. They make it start sooner and use a little more processor time. A strict build never starts them. |
| `--aot` | off | The output is published with Native AOT. See [Native AOT](protections.md#native-aot). |
| `--anti-debug light\|normal\|heavy` | off | Look for debuggers, profilers and hooks. Compute wrong values where one is found. Needs the `integrity` protection. See [Anti-debug](protections.md#anti-debug). |
| `--parser-tricks NAME,...\|all` | off | Write metadata that .NET runs and analysis tools fail to read. See [parser tricks](protections.md#parser-tricks). |
| `--secret TEXT --secret-guard M --secret-unlock M` | | Encrypt methods under a password. Give `--secret-guard` once for each method. See [password guarded code](protections.md#password-guarded-code). |
| `--no-harden` | hardening on | Extract the cheapest forms instead of hardened ones. |
| `--compile-threads N` | half the cores | Worker threads for compiling methods. |
| `--config PATH` | | Read options from a TOML file. |

`--help` lists every option except a few for working on the compiler. The pages about the compiler name those. The ones
left out of this table are under [Tuning options](#tuning-options) and [Licences](#licences).
[Protections](protections.md) covers the rest of the anti-debug and password options.

Methods are named as `Namespace.Type.Method` in `--methods` and `--deepen`. The secret options and `--why` take their
full signature. An example is `System.String Program::Reveal()`.

## Tuning options

The defaults suit most builds. These options trade size and speed for protection or are there for working on the
compiler.

| Option | Default | What it does |
|---|---|---|
| `--hardening-budget X` | 12 | How many times its cheapest form a value may cost. |
| `--mba-budget N` | 32 | The most operators of one of the generated engine's routines given a keyed form. It also limits the values of a method given a linear mixed boolean form. Those are off unless `--foldable linear-rewrites` is given. |
| `--hashed-equality-budget N` | 4 | The most comparisons of a method made on keyed values. |
| `--constant-budget N` | 6 | The most constants encoded in one method or in one routine of the generated engine. The program's own constants are always encoded on the generated engine. The limit is for the engine's own. |
| `--foldable NAME,...\|all` | none | Turn on forms that a simplifier can remove without a key: `identity-predicates`, `linear-rewrites`, `zero-terms`, `respelled-arms`, `literal-pairs`, `body-splits`. |
| `--opaque-edges N` | 45 | The percentage of eligible jumps written as opaque branches. On the bench engine it needs `--foldable identity-predicates`. |
| `--disperse N` | 0, or 2 with `--variant` or a level | The most blocks of a method written twice, up to 64. The copy that runs is chosen at run time. The generated engine writes at most two for each routine. The bench engine needs `--foldable respelled-arms`. |
| `--round-trip-passes N` | 1 | How many times each runtime body goes back through the IR on the bench engine. How many times the operators are rewritten on the generated engine. |
| `--instruction-set`, `--withhold`, `--fusion-positions`, `--level-bodies`, `--level-opcodes`, `--metamorphic` | | Store the program as records and shape them. See [Instruction sets and fusion](instruction-sets.md). |
| `--instrumentation loud\|silent` | off | React to a rewriting framework or a profiler. See [Anti-debug](protections.md#anti-debug). |

These act on the bench engine only.

| Option | Default | What it does |
|---|---|---|
| `--offload T.M,...` | none | Run the named methods of the injected runtime as bytecode at a level. The names are those in `CyutieVM.Runtime`. |
| `--offload-level L` | 1 | How many interpreters sit between an offloaded method and the machine. |
| `--nesting forwarded\|true` | `forwarded` | With `true`, the instruction set the machine runs has fewer operations than the levels beneath it use. Their operations are built out of several. The generated engine refuses `true` together with a level and ignores it otherwise. |
| `--regions-in-the-clear` | off | Leave the bytecode unencrypted. This is for debugging the compiler. |

## Keys and reproducible builds

Every protected build takes a fresh random nonce. Protecting the same input twice gives two different assemblies. To get
the same bytes again, give the same mark and nonce.

```
cyutievm MyApp.dll -o out/MyApp.dll --mark acme --nonce 00112233445566778899aabbccddeeff
```

`--emit-recipe PATH` writes the mark, nonce and input of a build to a TOML file. Use it to record how a shipped assembly
was made. A report-only run always uses a fixed development key schedule.

```mermaid
flowchart LR
    A["--mark acme<br/>--nonce 0011..eeff"] --> K[Same key schedule] --> S[Same seed] --> B[Same assembly]
    C["--mark acme<br/>(no nonce)"] --> R[Random nonce] --> D[Different seed] --> E[Different assembly]
```

## Licences

A mark given with `--mark` is only a name. Anyone can build with any name. A licence proves who made a build. It is an
ordinary certificate with a private key, issued by an authority you run. Its common name is the licensee.

```
cyutievm MyApp.dll -o out/MyApp.dll --licence acme.pfx --licence-password PW --authority authority.pem
```

| Option | What it takes |
|---|---|
| `--licence PFX` | A PKCS #12 file holding the licensee's certificate and its ECDSA private key. |
| `--licence-password PW` | The password that file is encrypted with. |
| `--authority PEM` | The authority's root and issuing certificates in one PEM file. Needed with `--licence`. |
| `--revocations CRL` | The issuing certificate's revocation list in DER or PEM form. Optional. |

The build uses the common name as its mark and signs the mark with the private key. It publishes the signature and the
certificate beside the [watermark](protections.md#the-watermark). The build is refused when the certificate does not
chain to the authority, is on the revocation list or has another name than `--mark` gives.

Anyone with the authority's certificates can then check an assembly:

```
$ cyutievm --verify-artifact out/MyApp.dll --authority authority.pem
licensee        : acme
licence         : 0E452B6BDAAA66502BDDCA4B824CCF43565B92B2
verdict         : built under a licence the authority stands behind
```

`--revocations CRL` checks the revocation list as well. The command exits with 0 when the licence is valid. It exits
with 2 when the licence is not valid or missing and with 1 when the assembly has no watermark or the command is wrong.

## The config file

`--config` reads settings from a TOML file. A build's settings can then be kept with the project. Every key is optional
except `schema`. A key left out keeps its default. An unknown key is an error. Under `[depth.level.N]` it is ignored
instead.

```toml
schema = 1

[protections]
without = ["paths"]

[protections.hardening]
budget = 12

[anti-debug]
level = "normal"
readers = ["debugger", "profiler", "integrity"]

[parser-tricks]
use = ["loader", "handlers"]

[compile]
threads = 4
```

An option that has a key in the file is refused beside `--config`, whether the file sets it or not. The others have no
key and go on the command line next to `--config`. These are the common ones:

- what a build is: `-o`, `--mark`, `--nonce`, `--emit-recipe`, the licence options and the password in `--secret`
- how it runs: `--engine`, `--strict-binding`, `--aot` and `--no-compile-ahead`
- the forms a simplifier removes: `--foldable`

### `[protections]`

| Key | Default | Value | Option |
|---|---|---|---|
| `plan` | all | A list of [protections](protections.md#the-protections). `"diversification:3"` runs one three times. `"diversification/engine mba:2"` repeats one stage. | `--protections` |
| `without` | none | A list of protections to leave out. The others run. A name cannot be in `plan` as well. | `--without` |
| `rounds` | 1 | How many times every repeatable protection runs. | `--rounds` |
| `disperse` | 0, or 2 with a variant or a level | The most blocks of a method written twice. | `--disperse` |
| `opaque-edges` | 45 | The percentage of eligible jumps written as opaque branches. | `--opaque-edges` |
| `round-trip-passes` | 1 | See [tuning options](#tuning-options). | `--round-trip-passes` |

`[protections.hardening]` holds the limits of the [hardening](cil-to-ir.md#hardening):

| Key | Default | Value | Option |
|---|---|---|---|
| `enabled` | `true` | `false` turns the hardening off. | `--no-harden` |
| `budget` | 12 | How many times its cheapest form a value may cost. | `--hardening-budget` |
| `mba` | 32 | The most operators given a keyed form. | `--mba-budget` |
| `constants` | 6 | The most constants encoded in one routine. | `--constant-budget` |
| `hashed-equality` | 4 | The most comparisons of a method made on keyed values. | `--hashed-equality-budget` |

### `[anti-debug]` and `[parser-tricks]`

| Key | Default | Value | Option |
|---|---|---|---|
| `anti-debug.level` | off | `light`, `normal` or `heavy`. | `--anti-debug` |
| `anti-debug.readers` | all | A list of `hooks`, `tracer`, `profiler`, `integrity`, `debugger`, `executor`, `layout` and `cpu`. | `--anti-debug-readers` |
| `anti-debug.keyed` | none | The full signature of one method. See [keyed methods](protections.md#keyed-methods). | `--anti-debug-keyed` |
| `parser-tricks.use` | none | A list of tricks and layers or `["all"]`. See [parser tricks](protections.md#parser-tricks). | `--parser-tricks` |

The [traps](protections.md#traps) of anti-debug are a protection. `without = ["traps"]` leaves them out.

### `[engine]`

| Key | Default | Value | Option |
|---|---|---|---|
| `priority` | `protection` | `protection`, `balanced` or `speed`. See below. | |
| `permitted-forms` | all | A table of the forms a build may use for each requirement. See below. | |
| `levels` | none | A table of forms fixed for an engine. See below. | |
| `description` | none | The path of a file that describes one whole engine. It is read relative to the config file. | |
| `names` | `chosen` | `chosen`, `misleading`, `traceable` or `art`. See [names](protections.md#names). Do not ship a `traceable` build. | `--mislead`, `--art`, `--traceable-names` |
| `variant` | 0 | Split the program across this many variants. | `--variant` |
| `metamorphic` | `false` | Records are written back under a new key each time they run. | `--metamorphic` |
| `instrumentation` | `ignored` | `ignored`, `loud` or `silent`. | `--instrumentation` |
| `instruction-set` | `machine` | `chosen` stores the program as records. See [instruction sets](instruction-sets.md). | `--instruction-set` |
| `fusion-positions` | 16 | The most patterns a build learns from its records. | `--fusion-positions` |
| `nesting` | `forwarded` | `forwarded` or `true`. Bench engine only. | `--nesting` |

`[engine.opcode-set]` limits the instruction set. `withheld` is a list of operations to leave out (`--withhold`) and
`widest` is the most operations or handlers it may have.

`permitted-forms` and `levels` take the names in [the table of forms](generated-engine.md#the-forms):

```toml
[engine]
levels = { "0" = { Program = "fragmented-blocks" } }

[engine.permitted-forms]
Store = ["host-locals-and-cells", "register-file-and-cells"]
```

`permitted-forms` has to leave at least two forms for a requirement. `levels` fixes a form instead. Engine 0 is the one
that runs the program.

`priority` only matters when the seed picks the `program-bodies` form. That form flattens control flow by going back to
the dispatcher after every block. Loops are several times slower with it than with the other forms.

- `speed` replaces it with one of the faster forms.
- `balanced` keeps it for most of the program. Most methods that loop or recurse and a few others get a second and
  faster form.

If the config fixes the Program form, `priority` has no effect on it.

### `[depth]`

| Key | Default | Value | Option |
|---|---|---|---|
| `depth` | 0 | How many more engines the engine runs inside. | `--depth` |
| `placed` | none | A list of methods and their levels: `["MyApp.Licence.Check=1"]`. | `--deepen` |
| `level-bodies` | 1 | How many handlers each kind of record has. | `--level-bodies` |
| `level-opcodes` | `encoded` | `encoded` or `canonical`. | `--level-opcodes` |
| `offload` | none | A string of runtime methods with commas between them. Bench engine only. | `--offload` |
| `offload-level` | 1 | How many interpreters sit above them. | `--offload-level` |

`[depth.level.N]` sets one level of a build with depth. Level 0 is the outermost. It takes `protections` (a list like
`plan`), `variant`, `disperse`, `opaque-edges`, `round-trip-passes`, `hardening-budget`, `metamorphic` and `crypto`. The
last one is `native` or `virtualized` and says whether the level keeps the cryptography as ordinary IL.

### `[selection]`, `[secret]` and `[compile]`

| Key | Default | Value | Option |
|---|---|---|---|
| `selection.types` | whole module | A list of types to virtualise. | `--types` |
| `selection.methods` | whole module | A list of `Namespace.Type.Method` to virtualise. Not together with `types`. | `--methods` |
| `selection.accept-readable` | none | A list of full signatures. These methods may ship readable beside the engine's copy. The build is refused otherwise. | |
| `secret.guards` | none | The full signatures of the methods to encrypt with commas between them. | `--secret-guard` |
| `secret.unlocks` | none | The full signature of the method that takes the password. | `--secret-unlock` |
| `secret.rounds` | 4096 | The rounds of the key derivation. | `--secret-rounds` |
| `compile.threads` | half the cores | Worker threads for compiling methods. | `--compile-threads` |

The password itself is never read from a file. A file that contains one is refused.

## Using the library

Reference `CyutieVM.Core`. The whole public API is in the `CyutieVM.Core` namespace.

```csharp
using AsmResolver.DotNet;
using CyutieVM.Core;

var module = ModuleDefinition.FromFile("MyApp.dll");

var options = new CompileOptions
{
    Keys = KeySchedule.ForNewBuild("acme"u8.ToArray()),
    EnableProtection = true
};

var result = new WholeProgramCompiler(options).Protect(module);

foreach (var refusal in result.Diagnostics.OfType<MethodRefusal>())
    Console.WriteLine(refusal);

Console.WriteLine($"{result.Report.MethodsVirtualized} virtualized, "
    + $"{result.Report.MethodsRefused} kept as CLR code");

result.Write("MyApp.protected.dll");
```

`Write` does not create directories. Give it a path whose folder exists. `Protect` changes the module in place and
returns a `ProtectionResult` with the written module, the diagnostics and a `ProtectionReport` of counts.
`EnableProtection` is off by default. Without it `Protect` only reports. Use `KeySchedule.Reproducible(licensee, nonce)`
for a reproducible build. `CompileOptions.Licence` takes a licence read with `Licence.Load`. `Licence.Check` verifies an
assembly. An unsupported target or combination of options throws `NotSupportedException` with a message that says what
to change.

```mermaid
classDiagram
    class WholeProgramCompiler {
        +WholeProgramCompiler(CompileOptions options)
        +Protect(ModuleDefinition module) ProtectionResult
    }
    class CompileOptions {
        +KeySchedule Keys
        +bool EnableProtection
        +EngineChoice StoredEngine
        +int Depth
        +ProtectionPlan Protections
        +AntiDebugLevel AntiDebug
    }
    class ProtectionResult {
        +ModuleDefinition WrittenModule
        +IReadOnlyList~Diagnostic~ Diagnostics
        +ProtectionReport Report
        +Write(string path)
    }
    class Diagnostic
    class MethodRefusal
    class LevelRefusal
    class WeakSecret
    WholeProgramCompiler ..> CompileOptions : reads
    WholeProgramCompiler ..> ProtectionResult : returns
    ProtectionResult o-- Diagnostic
    Diagnostic <|-- MethodRefusal
    Diagnostic <|-- LevelRefusal
    Diagnostic <|-- WeakSecret
```

## Reading the build report

A protected build prints a report. These are the lines worth reading first. They are from a default build of the `Calc`
program in [Protecting Calc one layer at a time](walkthrough.md) with `--nonce 00112233445566778899aabbccddeeff`.

```
  selection       : whole module
  engine          : generated, 99 types
  forms           : Seed: split-recovery
                  : ...
  host calls      : 15 through 1 entry point, 7 throw where they are reached
  tamper binding  : 86 readings of the assembly, 0 give wrong results silently
  plain values    : formed in 38 places
  keys            : mark 'anonymous', nonce 00112233445566778899aabbccddeeff
  hardening       : on
  protections     : loops, paths, branch, erasure, dissolution, shaping, naming, diversification, shuffling, integrity
  virtualized     : 2 of 2 methods
  kept as CLR     : 0
  crosses to      : 1 framework member, 0 framework types
  blob            : 4575 bytes
```

| Line | What to check |
|---|---|
| `virtualized` and `kept as CLR` | How much of the program is inside the engine. Anything kept as CLR is readable with the default engine. With a selection, both count the selected methods only. |
| `loops` | How many loops were written out turn by turn and how many have several copies. |
| `paths` | How many places pick one of several copies of the same code while the program runs. |
| `not selected` | With a selection, how many methods were left out of it. They stay CLR code. Anti-debug places nothing in them. |
| `host calls` | How many distinct calls into .NET the program makes. Each is visible at the boundary. One that throws where it is reached is listed below the line with its reason. |
| `host shims` | The number and size of the methods the build added for .NET to run in place of a member the engine cannot call as written. The out argument of `int.TryParse` needs one. Each is small and readable. The line is absent when there are none. |
| `crosses to` | How many distinct .NET members the engine calls and how many .NET types it checks values against. An analyst can see each of them. |
| `tamper binding` | How many separate readings of the finished assembly the engine makes. The second number is how many of them give the program wrong numbers without an exception when the assembly was changed. See [integrity](protections.md#integrity). |
| `plain values` | How many places of the engine form a value of the program that is hidden everywhere else. Most do it to index memory or to call .NET. |
| `forms` | Which form the seed picked for each requirement of the generated engine. |
| `keys` | The mark and whether the keys are fresh or fixed. |
| `secret strength` | With `--secret`, an upper bound on the password's strength. |
| `depth` and `placed` | How many levels the build asked for, the methods placed at a level and any placement it refused. |

## Troubleshooting

The protected assembly does not start
: Copy `runtimeconfig.json` next to it. The tool writes the assembly only.

A method you meant to protect is kept as CLR code
: Run without `-o` and use `--why` with its full name. The reason names the instruction or shape the compiler
  could not lift. Rewriting that part of the method is usually enough.

The build is refused
: The message says which options conflict or what the target is missing. .NET Framework, .NET Standard and
  anything below .NET 8 are refused.

The protected program behaves differently
: That is a miscompile and the most serious kind of bug. Report it with the input, the exact command line and the
  `--nonce`. See [CONTRIBUTING.md](../CONTRIBUTING.md#reporting-bugs).
