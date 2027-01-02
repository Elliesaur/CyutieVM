# Protections

Virtualisation is the main protection. The [IR hardening](cil-to-ir.md#hardening) is applied to every virtualised
method. This page covers everything else a build can do: the protection plan that shapes the finished module, depth,
password guarded code, anti-debug, integrity and the watermark.

## The protection plan

A protection is a named step. It has a phase, a rank, stages and a list of protections it must follow. The code is in
`Protection/Model`. `--list-protections` prints the registry.

| Phase | Acts on |
|---|---|
| Program | the assembly being protected, before its methods are compiled |
| Runtime | the engine and runtime code the build injects, after the backend has written it |

| Rank | What it changes |
|---|---|
| Representation | only how the code is written |
| Observations | how many observations an analyst needs |
| Substrate | what the analyst has to execute on |
| Function | the function computed |

Each protection names the ones it must follow. `ProtectionOrder` sorts the plan from those constraints. The order you
list protections in does not matter. A plan that cannot be ordered is refused before the build starts.

```mermaid
flowchart LR
    loops:::program
    paths:::program
    traps:::program
    branch:::program
    erasure --> dissolution
    dissolution --> shaping
    dissolution --> naming
    shaping --> diversification
    shaping --> shuffling
    naming --> shuffling
    diversification --> shuffling
    shuffling --> integrity
    shuffling -.-> caller["caller<br/>(your own stages)"]
    classDef program fill:#f4e8c1,stroke:#a08a3c
```

The four protections of the program phase run before lifting. What they add is compiled into the virtualised code like
the rest of the program.

### The protections

| Protection | Repeatable | Stages | What it does |
|---|---|---|---|
| `loops` | no | | Writes out loops with a fixed count and copies the others. See [loops and paths](#loops-and-paths). |
| `paths` | no | | Copies stretches of the program and picks one copy at run time. See [loops and paths](#loops-and-paths). |
| `traps` | no | | Makes a few numbers wrong for a few inputs while somebody watches. Only used with [anti-debug](#traps). |
| `branch` | yes | | Adds opaque branches to the program before it is lifted. |
| `erasure` | no | metadata stripper, secret registration stripper, guard stripper, interface stripper | Removes metadata the shipped module does not need. This includes the original methods, attributes and interfaces nothing uses. |
| `dissolution` | no | reachability walk, type merger | Removes every type and member nothing reaches. Merges types to reveal less of the module's structure. |
| `shaping` | no | round trip, inliner, signature draw, enum dissolver, residue check, engine inliner | Inlines the runtime's small routines, picks new signatures, dissolves enums and checks that no injected body names a type the copy removed. |
| `naming` | no | guard survivors, message stripper, renamer, attribute stripper | Gives everything [another name](#names) and strips exception messages and attributes. |
| `diversification` | yes | opening shuffler, engine live masks, engine image binder, mba diversifier, body diversifier, branch hardener, engine dispersal, engine split arms, engine constants, engine opaque edges, engine encoding, engine mba, engine number tricks | Rewrites the injected code itself so two builds of the same engine do not share bodies. It also puts keyed nonlinear identities on the engine's operators. |
| `shuffling` | no | member shuffler, handler layout, region wrap | Shuffles member order and rearranges exception handlers. |
| `integrity` | no | | Ties the program's constants to the assembly's data, code and metadata. See [integrity](#integrity). |
| `caller` | no | your stages | Present only when you pass `CompileOptions.AdditionalProtectionStages`, a list of `IProtectionStage`. Runs your own stages over the module as it will ship. |

Naming no protections runs all of them once. `--protections branch,naming` runs only those two.
`--protections diversification:3` runs one protection three times. `--rounds N` runs every repeatable one N times.
`name/stage:times` runs one stage of a repeatable protection several times each time it runs.

`--without loops,paths` runs everything except the named ones. In a config file this is `without = ["loops", "paths"]`
under `[protections]`. `loops`, `paths`, `traps`, `branch` and `integrity` can each be left out alone. The others follow
one another. A build is refused when it leaves one out and keeps a protection that has to follow it. The message names
both.

### Names

The seed picks a new name for everything in the output. That includes the engine and the classes of your program. There
are two ways to do it:

| Option | Names look like | What they tell an analyst |
|---|---|---|
| none | `ald39b6fee18d3`, `kl5ddfc777370e` | Nothing. All of them have the same shape. |
| `--mislead` | `AdvanceBytecodeCell`, `BranchInterpreterHeaderSigned`, `AlignVerifierMap2` | Something wrong. They read like the source of a textbook virtual machine. |

A misleading name has nothing to do with what its member does. A class of your shop may be called `BlockListFast` and
the routine that adds two numbers `AlignFrameSlot`. Somebody who trusts the names looks in the wrong places. So does a
tool that guesses from them. Somebody who ignores them loses nothing. The names cost no time at run time.

In a config file this is `names = "misleading"` under `[engine]`.

`--traceable-names` keeps the real names. It is for work on CyutieVM itself. Do not ship such a build. `--art` only
changes the bench engine. Its names form a picture down the member lists of a decompiler.

### Loops and paths

A trace of a protected program repeats itself wherever the program loops. That shows an analyst where a loop is and how
often it runs. `loops` and `paths` take that away.

`loops` first looks for loops that always run the same number of times. The compiler works the count out with its own
data flow analysis. It handles loops that count down or step by more than one. Such a loop with up to 16 turns is
written out turn by turn. No loop is left.

A loop that depends on the input keeps its exit test in every copy. It is right for any number of turns:

```csharp
// before
for (var at = text.Length - 1; at >= 0; at--) sum = sum * 33 + text[at];

// after with three copies
var at = text.Length - 1;
while (true)
{
    if (at < 0) break;
    sum = sum * 33 + text[at]; at--;
    if (at < 0) break;
    sum = sum * 33 + text[at]; at--;
    if (at < 0) break;
    sum = sum * 33 + text[at]; at--;
}
```

Each copy is compiled on its own. The copies use different masks, locations and instructions. The seed picks two to four
copies for each loop. A loop that an `await` or a `yield` enters in the middle stays as it is.

`paths` writes a stretch of code two or three times with the loops inside it. The program picks one of the copies when
it gets there. The pick follows from a random number the engine draws in every run. Two runs with the same input give
the same answer and leave different traces. A method that runs many times mostly stays with one copy to save time.

The same random number masks values the engine keeps while it works. The readings of [integrity](#integrity) use it as
well. Somebody who fixes it to get the same trace twice gets wrong results. [Every value is used
again](#every-value-is-used-again) shows how these parts hang together.

Writing out loops, copying loops and copying stretches each add at most 400 instructions to a method. A program grows by
at most a quarter for `loops` and an eighth for `paths`. Small programs may grow by more. Over 32 test programs both
together made the output 14% larger. The programs used 11% more processor time and took 3% longer. The `loops` and
`paths` lines of the build report count what was changed.

## Depth

Depth puts the engine that runs your program inside another engine. `--depth 1` compiles the program for an engine. That
engine and its programs are then the input to a second build. The outer engine runs the inner one and the inner one runs
your program.

```mermaid
flowchart TB
    P[Your program] --> B1[Build at level 1]
    B1 --> O1["Level 1 output<br/>an engine + its programs"]
    O1 --> RE[Read back in<br/>as a new input]
    RE --> B0[Build at level 0]
    B0 --> O0["Protected assembly<br/>the level 0 engine runs level 1,<br/>which runs your program"]
```

With the generated engine, `LevelChain` (`Compile/Depth`) compiles the deepest level first. It reads the output back in
and protects it again. The bench engine compiles an interpreter into bytecode and stacks it instead. See [the bench
engine](bench-engine.md#depth-on-the-bench-engine). Each level has an engine of its own.

`--deepen T.M=L,T.M=L` puts named methods at a deeper level. The rest of the program stays at level 0.

Depth is expensive. Keep it to one level and to the methods that need it. In [Protecting Calc one layer at a
time](walkthrough.md), one level took the assembly from 623 KB to 9.3 MB and its run time from 157 ms to 0.8 seconds.
The generated engine supports one level. A second one would multiply the cost again. The compiler refuses `--depth 2`
and a `--deepen` level of 2 there. The bench engine stacks up to two. Depth makes the program harder to read statically.
It does not stop an emulator. An emulator only has to run the outermost engine.

## Password guarded code

A build can encrypt chosen methods under a key derived from a password that the build does not keep. The program gets
the password from its user at run time and passes it to a method you name. The guarded methods can only be decoded when
the password is right.

```
cyutievm MyApp.dll -o out/MyApp.dll \
    --secret "the password" \
    --secret-guard "System.String Program::Reveal()" \
    --secret-unlock "System.Void Program::Unlock(System.String)"
```

```mermaid
sequenceDiagram
    participant U as User
    participant P as Program
    participant E as Engine
    U->>P: types a candidate
    P->>E: Unlock(candidate)
    E->>E: derive a key (4096 rounds)
    P->>E: call Reveal()
    alt right candidate
        E->>E: guarded regions decode
        E-->>P: result
    else wrong candidate
        E-->>P: the run ends with an exception<br/>the program cannot catch
    end
```

The unlock method must take one string or one character array the program allocated. Its own code runs once the key is
derived. Methods are named by their full signature as above. `--secret-guard` can be given more than once.
`--secret-rounds` sets the work factor of the derivation. The default is 4096.

The password locks the code of a guarded method, its numbers, its texts and its tables of numbers. A text or table that a
method without a guard uses as well stays readable. So does everything in the methods that a guarded one calls.

The build report gives an upper bound on the password's strength in bits. A ten-character password was reported as at
most 47 bits. Use a strong one. An attacker who has the assembly can guess offline.

The password is never written to a config file. The config reader refuses `secret`, `password` and `unlock` keys.

## Every value is used again

Nothing is checked and then forgotten. What a check finds is a number that another part needs to work. That part makes
a number for the next one. The last ones are the numbers your own code computes with.

```mermaid
flowchart TB
    LOOK["Anti-debug<br/>a look for a debugger, profiler or hook"] --> READ
    RUN["The random number of the run"] --> READ
    TRICK["Parser tricks<br/>a value only .NET reads correctly"] --> READ
    FILE["Integrity<br/>data, code and metadata of the assembly"] --> READ
    RUN --> PATHS["The path through your code<br/>and the masks of kept values"]
    READ["Readings<br/>each gives a number and some hide others"] --> CONST["The numbers in your code"]
    CONST --> OWN["Your own hash, cipher<br/>or licence check"]
```

- A look at the process is part of a reading. It adds nothing when nobody interferes. Anything it finds changes the
  number the reading gives.
- With `--anti-debug` or `--strict-binding`, a reading that takes long is kept under the number of a fast one. The
  hash of the whole assembly is kept this way too.
- The numbers in your code are stored masked with what the readings give. One number often needs several readings.
- Your own encryption is built from those numbers. Its keys and round constants are examples. It encrypts with wrong
  ones after a debugger was found or the file was changed.

This is a small cipher with `--anti-debug normal`. It encrypts the numbers 1 and 2:

| Run | First block | Second block |
|---|---|---|
| on its own | `A91C9D76374793AB` | `01498D1F38985F8D` |
| under a debugger | `00167E2BDFA831EB` | `001E3F3BFEA385E3` |
| under a debugger again | `11EC5902C1CF2BF2` | `23C30010F3CC0437` |
| with one letter of a name in the file changed | `85F2760086C6CC21` | `7700EC004E9A11FE` |

The program never says that it found something. The cipher has no code that asks. Taking a look out of the engine is a
change to the assembly as well and other readings cover it.

## Anti-debug

`--anti-debug light|normal|heavy` makes the output look at the process it runs in and compute wrong values where it
finds a debugger, profiler or hook. It is off by default and has two parts.

The first part is the engine. It looks in many places. What it finds is mixed into the same readings that
[integrity](#integrity) makes of the file. The constants the program computes with only come out right when it finds
nothing and the file is untouched. [Every value is used again](#every-value-is-used-again) follows such a value to the
end. Jumps written over code are looked for again while the program runs. The routines that run most often leave this
out. The level makes no difference here.

Up to 24 routines keep no number at all. Each works its numbers out again every time it runs. They come from a reading
of the assembly, the looks at the start of the program, a look for a debugger at any thread and one more look. A number
exists only while the routine uses it. A program that waits for input has none of them in its memory. Neither the file
nor the compiler of the runtime ever sees one. A routine that has run 32 times keeps what it found to save time. The
`late numbers` line of the build report counts these routines.

Every other routine reads anew each time where that is fast. It stops after about a thousand runs. What takes longer is
kept and masked with one of the fast readings. The engine drops what it keeps when the program waits for input or writes
output. It also does so from time to time while it works and then looks at the process again. The longer a program runs,
the less often that happens. It never happens twice within a quarter of a second. What was read from the file on disk is
kept for the whole run. The file may have been replaced since.

The second part is the readers. They are compiled into the program and virtualised with it. They only change numbers
that end up in data. A number that a jump or an address depends on is left alone. A program with no suitable number gets
no readers. The build report says so. The readers add what they find to a few words they share. Your program's numbers
are masked with those words. The `integrity` reader adds to the same ones.

| Level | Where the program's readers run |
|---|---|
| `light` | at the entry and a few cold sites |
| `normal` | at more cold sites |
| `heavy` | at many sites. A site that has run often looks at every sixteenth call. |

`--anti-debug-readers` chooses what is looked for. The default is everything.

| Reader | What it looks for | Engine | Program |
|---|---|---|---|
| `hooks` | a jump or breakpoint written over the start of a routine. On x64 the engine follows the first instructions of nearly all its routines. It finds any that leave the routine or call something that does not return in a way the compiler does not write. It also looks for an assembly the program does not use | yes | yes |
| `profiler` | the environment variables that start a profiler, a tracer, a startup hook or an edit and continue host. On Linux the engine also finds `LD_PRELOAD`, `LD_AUDIT` and a variable that was deleted since. A machine that preloads a library for every program gets wrong results | yes | yes |
| `debugger` | an attached debugger. In the engine on Linux also a process whose addresses are the same in every run | yes | yes |
| `tracer` | a tracing session that has the runtime's own events enabled | | yes |
| `integrity` | bodies and data in the mapped image that differ from what the build wrote | | yes |
| `executor` | something other than the runtime's own compiler executing the module's code | | yes |
| `layout` | a stack that is not where the runtime puts it. The position is compared with the collected heap | | yes |
| `cpu` | instructions of the processor that compute something else than a software version of the same work | | yes |

The build report says how many routines the engine looks at. It leaves out the few that have to end with a jump.

The engine does not look for other assemblies in a library or in a program that loads assemblies itself. It also leaves
this out when a referenced assembly was not found. The build report says what is looked for.

There is no branch on a result for an analyst to find and patch. Somebody who knows what is looked for can still hide
it. This slows an analyst down and does not stop one.

### Traps

A wrong answer tells an analyst that a check is still there. A right answer tells them that they got past it. Traps make
that second answer unreliable.

A trap sits on a number of the program. While somebody watches, the number is off by a little for one input in eight. In
code that repeats it is one in 64. The inputs 0, 1 and -1 always look right. Everything else about the run is normal.

The readers `debugger`, `tracer`, `executor`, `layout` and `cpu` only set traps off. `hooks`, `profiler` and `integrity`
find changes to the program. They still make every number they reach wrong.

The engine looks for a debugger as well and is not quiet about it. The traps come into play once somebody has hidden the
debugger from the engine. The two look for it in different ways.

`light` sets up to 2 traps, `normal` up to 6 and `heavy` up to 16. At most a third of them are in code that repeats. The
build report says how many there are. `--without traps` leaves them out. Every reader is then loud. The same goes for a
program with no number a trap could sit on. A build with `--anti-debug-keyed` has no traps because its decoys do the
same job.

### Keyed methods

`--anti-debug-keyed METHOD` names a static method of your own that takes a `ulong` and returns it unchanged. Each call
to it returns the value it was given on a clean run and a decoy when a reader sees something. You choose which of your
values depend on a clean process this way. Pass it a key of your own encryption and everything encrypted with that key
depends on it too. The program then has readers whatever its numbers are.

With [`--aot`](#native-aot) the engine does not look. Only the readers that work in a Native AOT program are used.

With `--types` or `[selection]`, readers and keyed calls go into the selected methods only. A method left as CLR code
cannot read the values their results are mixed into. A keyed call in a method outside the selection returns the value on
every run. The build report names each such method.

Anti-debug requires the `integrity` protection. A build that asks for anti-debug without it is refused.

`--instrumentation loud|silent` is a lighter option that looks for rewriting frameworks and profilers. `loud` stops at
the entry and says what it found. `silent` has the engine look for what `hooks` and `profiler` name above. It works
without `--anti-debug` too. With `--aot`, without `integrity` or on the bench engine it binds the key material to a
clean process instead. An instrumented run then usually ends in an exception.

The engine also draws a random value in every run and keeps what follows from it. A run whose value was replaced with a
fixed one computes wrong results. This needs `integrity` and no option.

## Integrity

The `integrity` protection ties the program's own numbers and texts to the finished assembly. Routines all over the
engine each read a different part of the running image. Some read all of it. That includes the resources the program
embeds. The constants the program computes with and its texts are masked with what those readings return. With
`--anti-debug` the looks at the process are part of the same readings.

```mermaid
flowchart LR
    IMAGE[Data, code, metadata and resources<br/>of the running image] --> R[Many separate readings]
    R --> N{Same bytes as<br/>the build wrote?}
    N -->|yes| RIGHT[The program's constants<br/>and texts are right]
    N -->|no| WRONG[They are wrong<br/>and the program carries on]
```

There is no check to remove and no message. A changed assembly starts, runs and gives a wrong answer. Most of its texts
are other ones. That goes for messages, file names and what the program compares its input with. A text stays sealed in
memory until a method that uses it runs. Numbers work best in a program that computes with large ones of its own. A
hash, a cipher and a licence check are examples. A program with few numbers and texts has its other constants tied as
well. A changed copy of it usually fails with an exception. A small program only runs some of the readings. A change of
a few bytes may then go unnoticed. `--anti-debug` and `--strict-binding` make this rare. Their late numbers follow from
the whole assembly.

The `tamper binding` line of the build report says how many readings the engine makes and how many of them only give
wrong results. Names are part of the metadata. Renaming the members changes the readings too. Every protection that
rewrites bodies runs before `integrity`.

The readings differ in kind. Some read the bytes of the mapped file. Some ask the runtime for the code it runs. Others
use what the runtime worked out from the metadata, such as row numbers and signatures. Every kind is used in every
build. How each reading hashes, keeps its result and calls the runtime is random as well. Readings of one kind do not
look alike. The keys of the build decide all of it. One mark and nonce always give the same assembly and another nonce
gives another arrangement.

What a reading returns is masked with an address of the run. The values of one run are of no use in another. With
`--anti-debug` or `--strict-binding` less is kept. [Anti-debug](#anti-debug) describes this. A changed assembly mostly
gives the same wrong result every time it runs. With `--anti-debug` the wrong result usually differs from run to run.

A reading gives the same number in every run. Somebody could run the untouched file once, record the numbers and put
them into a changed copy. The values the engine computes with are therefore masked with bytes of the assembly as well.
The place of those bytes depends on the value. There is no fixed number to record and a changed copy computes something
else.

This makes a changed copy expensive to run. It is still possible with enough work for somebody who keeps the untouched
file beside the copy.

### Strict binding

Somebody who knows every kind of reading can answer all of them from an untouched copy of the file. `--strict-binding`
adds more kinds of reading. They go through private members of the runtime, its own records, the process and the file.
Some routines also work their numbers out as they run, like those of [anti-debug](#anti-debug). What all of these find
goes [the same way](#every-value-is-used-again) into the numbers of your program. Use it together with `--anti-debug` to
have the engine look at the process too.

An output bound this way runs on one system. That is x64 Linux by default and x64 Windows with
`--strict-binding windows`. There is no output for both. An attacker would pick the system that makes it easiest.

Where the engine looks for hooks, a strict build looks for more. The code that runs for a routine has to be the code the
runtime compiled for it. It has to start the way the runtime recorded when it compiled it. No instruction of it may
leave the routine. A call may only go to the framework, to a native library or to code the runtime compiled. That code
may not change once it was written. Nothing may be put into the gaps around it. The engine remembers the code and
compares it again as it works. It also does so when the program waits and right before it goes on.

The runtime has to use its own compiler. That compiler may only use objects whose methods are in a library. Nothing may
have written to the code of the runtime, of its compiler or of the framework. The pointers the loader filled in have to
lead to a library that belongs there. A program that writes code itself gets wrong results. One that uses Harmony is an
example. A run with `DOTNET_EnableWriteXorExecute=0` gets wrong results too.

The rest depends on the system:

| | Linux | Windows |
|---|---|---|
| Memory that can run | all of it has a name and cannot be written to | the loader knows every library in it |
| Libraries | nothing was loaded ahead of what .NET needs. No library is missing from the list of the loader or uses the name of another. Nothing wrote to the code of any | only the runtime and the framework are looked at |
| Code that was written over and put back between two looks | the kernel remembers who else opened the memory with the compiled code to write. It also remembers a write to it or to the memory of the process as a file. Even a very short one is found | found in the runtime and the framework because Windows no longer shares their pages then. Not found in compiled code |
| Breakpoints of the processor (only with `--anti-debug`) | the engine takes all four of each thread that runs it. Nobody can set one from outside | the engine looks whether one is set |

Less is looked at on Windows. Virus scanners change the system's own libraries there and add memory without a name to
every process. Somebody else who does the same is not found. Choose Linux where you have the choice. Strict binding for
Windows has only been run under Wine so far.

On Linux, whoever opens the memory with the compiled code to write has to wait for up to 45 seconds first. A program
that only reads it or lists what the process has open changes nothing. Where the kernel offers no file leases or has no
`inotify` instance left, the engine still compares the code. It then learns nothing about changes in between. Somebody
with enough rights over the process can get around this too. A change that lasts for milliseconds may go unnoticed.

To take the breakpoints on Linux, the engine starts a copy of its own process for a moment. That copy has to be allowed
to trace it. A system with `kernel.yama.ptrace_scope` at 2 or 3 does not allow it. Neither does a container that forbids
`ptrace`. The program gives wrong results there.

The input has to target .NET 10 or 11. The output has to run on that version. It reads its own file as it runs. The file
has to stay where it is and as it is until the program ends. It cannot be loaded from bytes in memory. On another system
the program gives wrong results or stops. Profilers and coverage tools that rewrite code have the same effect. The
option is off by default and cannot be used with `--aot`.

## Native AOT

Pass `--aot` when you publish the output with Native AOT. That program is machine code with no assembly, metadata or IL
inside it. CyutieVM leaves out everything that reads those: the readings of [`integrity`](#integrity), the check of the
names and the anti-debug readers that need them. Parser tricks are refused. The Native AOT compiler has to read the
assembly.

Everything else stays. The methods still run in the virtual machine with their values hidden. There is no binding to the
file. Changing the native program is not noticed. Without `--aot`, an output published this way stops with an exception
when it runs.

## Parser tricks

`--parser-tricks all` adds metadata that .NET runs normally and that the libraries behind decompilers and deobfuscators
fail to read: dnlib, AsmResolver, Mono.Cecil and System.Reflection.Metadata. Name single tricks or whole layers to use
fewer. A config file has the same list under `[parser-tricks]`:

```toml
[parser-tricks]
use = ["all"]
```

| Layer | What it aims at |
|---|---|
| `loader` | how a library opens the module |
| `members` | how it reads types, methods, signatures and attributes |
| `handlers` | how it reads exception tables |
| `bodies` | how it reads and decompiles code |

The tricks need the [`integrity`](#integrity) protection. Its readings cover the bytes of every trick but
`shared-resources`. The engine also takes numbers out of the tricks as it runs. They are readings of their own and mask
the numbers of your program [like all others](#every-value-is-used-again). A signature one of them added and what one of
its methods returns are examples. Removing or repairing a trick changes those numbers and the program computes with
wrong ones.

`all` leaves out the tricks that stop `Assembly.GetTypes` in the program itself: `alternating-fields`,
`attribute-own-enum`, `deep-array`, `expanding-static`, `long-inheritance`, `missing-interface`, `referenced-override`
and `reversed-fields`. It also leaves out `shared-attribute-names`. That one stops the program from reading its own
assembly attributes. Name those to use them.

With `all`, an assembly grows by about 16 MB. Tools you use on the protected assembly fail in the same way. Other
projects cannot reference it. It cannot be trimmed or compiled ahead of time. The tricks stop tools from opening the
file. They do not stop somebody who writes a reader of their own.

`hidden-handlers` and `inner-branch` need .NET to optimize the code it compiles. With `DOTNET_JITMinOpts=1` or under a
debugger that turns optimizing off, the program stops with an `InvalidProgramException`. A build of a program compiled
in Debug mode is not affected. Leave the two out by naming the other tricks if you have to debug the output that way.

Most tricks add something the program does not use. Somebody who writes a reader can remove what nothing uses. The ones
marked "the engine's" in the table below are made of code and data the program runs. They stay. A tool written to expect
one of them can still undo it.

These are all the tricks. No tool is stopped by every one of them. A build uses one of the three `framework` tricks and
one of the two `module-arity` and `module-depth` tricks.

| Trick | Layer | Acts on | Stops a tool from |
|---|---|---|---|
| `runtime-version` | loader | the version text | opening |
| `header-size` | loader | the .NET header | identifying |
| `shared-resources` | loader | Windows resources | identifying |
| `framework-short` | loader | the target framework | opening |
| `framework-version` | loader | the target framework | opening |
| `framework-long` | loader | the target framework | opening |
| `module-arity` | loader | module attributes | opening |
| `module-depth` | loader | module attributes | opening |
| `shared-references` | loader | assembly references | opening |
| `shared-keys` | loader | assembly references | opening |
| `shared-assembly-names` | loader | assembly references | opening |
| `live-references` | loader | the engine's assembly references | opening |
| `shared-attribute-names` (by name only) | loader | assembly attributes | opening |
| `deep-namespace` | loader | type names | opening |
| `module-rows` | loader | the module table | opening |
| `short-stream` | loader | the metadata streams | opening |
| `long-stream` | loader | the metadata streams | opening |
| `looping-types` | members | types of locals | reading, saving |
| `looping-references` | members | types of locals | reading, saving |
| `looping-pointers` | members | types of locals | reading, saving |
| `missing-modifier` | members | types of locals | reading, saving |
| `many-modifiers` | members | types of locals | reading, saving |
| `doubling-types` | members | types of locals | reading |
| `doubling-parameters` | members | methods | reading |
| `modifier-element` | members | types of locals | reading, saving |
| `modifier-count` | members | types of locals | reading, saving |
| `modifier-rank` | members | types of locals | reading, saving |
| `modifier-pointer` | members | types of locals | decompiling |
| `short-locals` | members | types of locals | decompiling |
| `missing-type-modifier` | members | generic types | reading, saving |
| `struct-data` | members | the engine's static data | saving |
| `spelled-members` | members | the engine's members | repairing |
| `hidden-methods` | members | methods | decompiling |
| `hidden-types` | members | the engine's types | decompiling |
| `nested-types` | members | nested types | decompiling |
| `nested-types-deep` | members | nested types | reading, decompiling |
| `hidden-nesting` | members | nested types | reading |
| `nested-module` | members | nested types | reading, decompiling |
| `long-inheritance` (by name only) | members | base types | decompiling |
| `long-constraints` | members | generic parameters | decompiling |
| `wide-generic` | members | generic parameters | reading |
| `deep-array` (by name only) | members | field types | reading, saving |
| `looping-export` | members | exported types | reading, saving |
| `alternating-fields` (by name only) | members | field lists | reading |
| `reversed-fields` (by name only) | members | field lists | reading |
| `alternating-parameters` | members | parameter lists | reading, saving |
| `extra-parameter` | members | parameters | reading |
| `shared-names` | members | member names | reading |
| `shared-signatures` | members | method signatures | reading, saving |
| `shared-attributes` | members | attributes | reading |
| `attribute-depth` | members | attributes | reading, decompiling |
| `attribute-name-depth` | members | attributes | reading |
| `attribute-enum` | members | attributes | reading |
| `attribute-arity` | members | attributes | reading |
| `attribute-parameter` | members | attributes | reading, saving |
| `attribute-prolog` | members | attributes | reading |
| `attribute-kind` | members | attributes | reading |
| `attribute-bracket` | members | attributes | reading |
| `attribute-length` | members | attributes | reading, decompiling |
| `nullable-types` | members | attributes | reading, decompiling |
| `nullable-methods` | members | attributes | reading, decompiling |
| `nullable-fields` | members | attributes | decompiling |
| `property-method` | members | properties | saving |
| `property-field` | members | properties | saving |
| `missing-signature` | members | properties | saving |
| `missing-events` | members | events | saving, decompiling |
| `missing-interface` (by name only) | members | interfaces | saving |
| `referenced-override` (by name only) | members | overrides | saving |
| `bad-permission` | members | security declarations | saving |
| `empty-marshalling` | members | marshalling | saving, decompiling |
| `twin-methods` | members | the engine's methods | reading, decompiling |
| `one-name` | members | the engine's parameters | decompiling |
| `twin-overrides` | members | the engine's methods | reading, decompiling, saving |
| `doubled-data` | members | the engine's static data | reading, saving |
| `empty-resource` | members | resources | saving |
| `repeated-resource` | members | resources | reading |
| `expanding-static` (by name only) | members | static fields | reading |
| `attribute-own-enum` | members | attributes | reading |
| `looping-handler` | handlers | exception handlers | reading, saving |
| `sleeping-handler` | handlers | exception handlers | saving, decompiling |
| `nested-handlers` | handlers | exception handlers | decompiling |
| `last-handler` | handlers | exception handlers | saving, decompiling |
| `hidden-handlers` | handlers | the engine's exception handlers | reading, decompiling |
| `shared-bodies` | bodies | method bodies | reading, saving |
| `missing-call` | bodies | method bodies | saving |
| `short-code` | bodies | method bodies | searching |
| `many-operators` | bodies | method bodies | decompiling |
| `nested-calls` | bodies | method bodies | decompiling |
| `many-branches` | bodies | method bodies | decompiling |
| `nested-loops` | bodies | method bodies | decompiling |
| `odd-clauses` | handlers | the engine's exception handlers | saving, decompiling |
| `long-headers` | bodies | the engine's methods | reading, decompiling |
| `many-prefixes` | bodies | method bodies | decompiling |
| `many-locals` | bodies | method bodies | decompiling |
| `counted-locals` | bodies | method bodies | reading, saving |
| `split-sum` | bodies | method bodies | decompiling once cleaned |
| `negative-switch` | bodies | method bodies | saving |
| `copied-switch` | bodies | method bodies | cleaning |
| `inner-branch` | bodies | the engine's code | saving, decompiling |
| `stale-calls` | bodies | the engine's code | saving |
| `boolean-number` | bodies | the engine's numbers | cleaning |
| `mixed-number` | bodies | the engine's numbers | decompiling |
| `pointer-number` | bodies | the engine's numbers | decompiling |
| `boolean-branch` | bodies | the engine's code | cleaning |
| `reference-branch` | bodies | the engine's code | cleaning |
| `single-branch` | bodies | the engine's code | cleaning |

## The watermark

Every protected build contains its mark: the licensee identifier given by `--mark` and the build nonce. The mark is
stored in the clear and is the start of the key material. Changing it changes every key and the program no longer runs.
It is the initial data of the field `cyutie~mark` in the static class `cyutie~`. The class is in the namespace `cyutie~`
with every other injected type. The data starts with the bytes `cyutie~` and a zero. The licensee identifier and the
nonce follow, each after a four-byte length. Anyone can read it. A researcher can recognise a protected assembly and
tell which build it is. `WatermarkIdentifier` in the public API identifies which of a list of candidate marks built a
given assembly.

A build made with `--licence` also publishes the licensee's certificate and a signature over the mark. The name can then
be verified. See [Licences](usage.md#licences).
