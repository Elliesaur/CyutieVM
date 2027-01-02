```text
     /\_/\                    _   _
    ( o.o )      __ _  _ _  _| |_(_)___
  .--m---m--.   / _| || | || |  _| / -_)
  |         |   \__|\_, |\_,_|\__|_\___|
  |   V M   |       |__/
  '---------'
```

# CyutieVM

CyutieVM is an obfuscator for .NET. It compiles your methods into programs for a virtual machine and writes that virtual
machine, the engine, into the assembly with them. The original code is removed. Every build gets a different engine. The
build's seed decides how it stores values, finds the next operation and makes calls.

The output runs on the normal .NET runtime the program targets. There is no native code and no extra file to ship.

AI was used. If you do not like it, that is totally okay, just do not use this program and stay cyute.

It is built on [AsmResolver](https://github.com/Washi1337/AsmResolver) and [Echo](https://github.com/Washi1337/Echo).

This is a preview, version 0.1.0-preview.1. It is ready to try on small and medium console programs. [What
works](#what-works) says what to expect. Run the protected program and compare it with the original before you ship it.

## See it in action

https://github.com/user-attachments/assets/7064ba9e-ae6a-49d2-969d-a15ee9a8d814

## So how is this different from other .NET VMs?

CyutieVM is ... cute!

Well, aside from that it also has the unique ability to (entirely-ish) remove the concept of a .NET Type (class) and Module (Assembly because we know .NET really only has 1 module per assembly c'mon...).

Other obfuscators which feature VMs might attempt to hide a method of code, or a part of a method of code. Some even might hide a type (RegiVM...? \[rest in pieces\]).

CyutieVM just entirely removes types, methods, fields, modules and so on. They just don't exist.

The primary aim of CyutieVM is to prevent someone from getting perfect IL code back from a protected program whilst making sure the use of CyutieVM is not hidden.

## History

This project started off as a second version of RegiVM, and quickly turned into something way larger than I ever intended. It has taken many months of work to get it to the point where I am happy to go ahead and "release" it publicly.

Timeline roughly:
- November 2025 - Rough idea of making a second VM with different incorporated features and a more register-focused VM that really was a bit more interesting.
- February 2026 - Picture became clear when it came to exactly what operations will occur and what the instruction set would be (7 instructions).
- April 2026 - Started programming initial version, poorly implemented but the watermarking was the best part.
- May 2026 - Really kicked up dev work here and thought about exactly how instruction sets will interact with the surrounding normal VM features.
- July 2026 - Yeah, all that work before? Yeah. Let's not.
- August 2026 - Comfortable enough to say I had something really good coming together.
- September 2026 - Threw a sample at AI and it took an hour to get the end. It had major flaws. Back to the drawing board. This was kind of when I gave up on the bench engine.
- October 2026 - Realised this entire thing could be way better if it just had a description of an engine to build for each build.
- December 2026 - A very, very meh but interesting project none-the-less.
- Today - ... idk, cyute?

## Before and after

Here is a method from a tiny console program whose `Main` prints `Calc(3, 4)`. Below it is what ILSpy shows after a
build with the default protections.

```csharp
static long Calc(long a, long b) => (a + b) * a;
```

`Calc` and `Main` are gone. The new entry point starts the engine on its own thread and waits for it. Up to four more
threads compile the engine while the program starts:

```csharp
internal static void bl3a3fda3090eb()
{
    tcd7d7c33153d4.cx1b7df8abe9c6 = CultureInfo.CurrentCulture;
    ald39b6fee18d3.bn4073a3217aee = CultureInfo.CurrentUICulture;
    Thread thread = new Thread(dh1147d202b350.kh827513b14d44, 33554432);
    thread.Start();
    krf22a1fbf1df9.sn1dc6d413fd42();
    thread.Join();
}
```

`Calc` itself is now one routine among about 400. It is 4,815 bytes of IL. Part of it looks like this, trimmed and with
comments added:

```csharp
long num = (long)kl5ddfc777370e.fhfba8c47eb999(707UL, A_1);         // a key value the engine wrote at start up
long num2 = num | 1L;
...
if (num14 + num21 != 1272393238913194947UL)                         // stop unless entered at the right place
{
    throw ald39b6fee18d3.cs2c6f44dd743c(null, 5163564253353833729L, 0L);
}
num21 = xn342184052172.fb819bd845c5ff(1UL, 0UL, A_1);               // take a as a masked word
num19 = dk6ecdfe368c91.im35c3d61acce4;                              // and what it is masked with
num14 = xn342184052172.fb819bd845c5ff(1UL, 1UL, A_1);               // take b
num22 = hj0628d2c68375.pm96845beffef6;
...
num21 += num14;                                                     // part of a + b
...
num33 = num45 * (num46 ^ ...) + num32;                              // part of (a + b) * a
```

The add and the multiply are still in there. `a` and `b` are each stored as two words: a masked value and its mask. The
engine derives the keys for them when it starts. The program still prints 21.

## How it works

```
  your methods (CIL)
      |   normalise the module, lift each method into an IR (an e-graph), harden it
      v
  IR  <------------------------------------------- engine description
      |   lowered against the description,           one form for each job the engine has:
      |   then lifted into engine-neutral programs   storing, masking, holding the program,
      v                                              moving control, calls, ...
  programs                                           picked by the build's seed, then fitted
      |                                              to the programs
      v
  engine compiler  <------------------------------ (the same description)
      |   writes the engine as IL, in the forms that were picked
      |   writes each program for that engine
      v
  protected assembly: a stub entry point, the runtime, and the programs
```

The description is picked first. Lowering needs to know where the engine keeps values and what each operation costs.
Each job has several forms and the seed picks one of each. Here are two builds of the same `Calc` program with different
nonces:

```
                 --nonce 0011...eeff                        --nonce d2f2...92b2
  Store          operand-stack-and-cells                    register-file-and-cells
  Masking        new-coat-every-time                        xor-add-per-site
  Program        forward-threaded-blocks                    block-closures
  Control        next-in-store-by-target-table              three-clocks
  Activation     torn-records                               linked-records
  Boundary       borrowed-hands                             one-time-letters
  Readiness      per-region-independent-keys                room-by-room
```

Names, member order and keys come from the seed as well. A tool written for one build's engine will not work on another
build without changes. [The generated engine](docs/generated-engine.md) explains each job and its forms.

## What else it can do

The default build is the engine plus a protection plan. The plan rewrites the engine's own code and copies parts of your
program. A loop that always runs seven times is written out seven times. A loop that depends on the input gets several
copies in a row that each keep the exit test. Other stretches exist two or three times and every run picks its own way
through them:

```
  first run:   A --> B2 --> C1 --> D
  second run:  A --> B1 --> C3 --> D     same input, same answer, another trace
```

The pick comes from a random number that also masks values the engine keeps. Fixing it to get the same trace twice
gives wrong results.

`--without loops,paths` leaves this out. On top of the default you can switch on the following.

### Programs as records

`--instruction-set chosen` stores your methods as records that small handlers execute, the way an emulator runs
instructions. The handlers are made for the program, one per kind of operation it uses. It hides less than the
default in one way: constants of your program can be read from the engine's memory while it runs.

```
  position --> hash --> table entry --> record --> unmask the head --> comparison tree --> handler
                                                                             |
                                                                             +--> unknown head: refused
```

`--level-bodies 3` gives every kind three handlers, each reading its record's fields in a different order.
`--metamorphic` makes every handler write its record back under a new key each time it runs. The bytes of the program
change while it executes. [Instruction sets and fusion](docs/instruction-sets.md) has the details.

### Depth

`--depth 1` protects the protected output again. The engine that runs your program becomes a program itself,
run by a second engine with a description of its own.

```
  outer engine
    runs: the inner engine, compiled to bytecode
            runs: your program
```

It is expensive. `--deepen` sends only the methods that need it. The generated engine supports one level.

### Anti-debug

`--anti-debug normal` makes the program look for three things: an attached debugger, the settings that start a profiler
or a hook, and jumps or breakpoints written over its code. The engine looks in many places. Your own methods get checks
too if they compute with numbers. There is no `if` on the result. It is mixed into values the program goes on to use.

```
  clean machine:  nothing is found  -->  values are right  -->  prints 21
  debugger:       one is found      -->  values are wrong  -->  carries on with garbage
```

Every value is used again somewhere else. What a look finds goes into a reading of the assembly. That reading masks the
numbers in your code. Your own encryption computes with those numbers:

```
  look for a debugger --> reading of the assembly --> numbers in your code --> your own cipher
```

A cipher under a debugger encrypts to something else and never says why. [Every value is used
again](docs/protections.md#every-value-is-used-again) shows an example.

Somebody who hides the debugger from the engine meets the traps next. The program then looks right and a few of its
numbers are off by a little for a few inputs.

That leaves no single check to find and patch out. Somebody who knows what is looked for can still hide it. The checks
only look at the normal .NET runtime. They do not notice an emulator or interpreter running the program.

### Integrity

The engine reads the data, code and metadata of the assembly in many places while it runs. The numbers your program
computes with are masked with what it reads. A copy that was patched or renamed computes something else. With
`--anti-debug` these readings also contain what the engine found out about the process. Hiding the debugger does not
help with a changed file and an untouched file does not help under a debugger.

### Password guarded code

`--secret`, `--secret-guard` and `--secret-unlock` encrypt chosen methods under a key derived from a password that the
build never stores. The methods can only run after your program has been given the right password at run time. A weak
password can still be guessed. The build report gives an upper bound on its strength.

### Watermark and recognising a build

Every protected assembly is marked. Threat researchers and other tools can recognise one by it. Everything CyutieVM
injects is in the namespace `cyutie~`. The static class `cyutie~.cyutie~` has a field named `cyutie~mark` whose initial
data is the build ID. From the default `Calc` build, in dnSpyEx's IL view:

```
.field assembly static initonly valuetype 'cyutie~.cyutie~'/'cyutie~mark' 'cyutie~mark' at I_00002050
.data cil I_00002050 = bytearray (
    63 79 75 74 69 65 7e 00 00 00 00 09 61 6e 6f 6e
    79 6d 6f 75 73 00 00 00 10 00 11 22 33 44 55 66
    77 88 99 aa bb cc dd ee ff
)
```

The data starts with the bytes `cyutie~` and a zero. The mark (`anonymous` here, set with `--mark`) and the build nonce
follow, each after a four-byte length. It is stored in the clear. Every key the engine uses is derived from it and
changing it stops the program from running. The library can tell you which of a list of marks built a given assembly. A
build made with a [licence](docs/usage.md#licences) is signed and its name can be verified.

## What it costs

Every layer makes the assembly bigger and slower. This is the `Calc` method from [Protecting Calc one layer at a
time](docs/walkthrough.md). Each step adds one layer:

![Assembly size and run time of Calc at each step](docs/images/climb.svg)

The default build (step 6) is a good place to stop for most code. Steps 7 to 10 cost very little on top of it.
Depth costs far more.

`Calc` is tiny. The size and start-up time grow with the number of methods. These are three small programs that use
collections, records and LINQ, in a default build:

| Program | Size before | Size after | Run before | Run after |
|---|---|---|---|---|
| LRU cache | 11 KB | 2.5 MB | 64 ms | 0.42 s |
| Inventory | 13 KB | 6.5 MB | 72 ms | 0.46 s |
| Grouped sales report | 11 KB | 5.0 MB | 61 ms | 0.44 s |

Nearly all of that time is the JIT compiling the engine as the program starts. Up to four background threads share that
work. The program starts sooner and uses roughly 35 to 50% more processor time in total. `--no-compile-ahead` leaves
them out. A strict build never starts them. A build with anti-debug starts more slowly because all of its methods are
compiled with full optimization from the first call. Code that computes in tight loops is slower for as long as it runs.

## Quick start

Build the tool and install it from the package the build makes. The .NET 10 SDK is needed.

```
dotnet pack CyutieVM -c Release -o package
dotnet tool install --global CyutieVM --prerelease --source ./package
```

Then protect a program:

```
# See what can be virtualised and why anything was refused. Writes nothing.
cyutievm MyApp.dll

# Write the protected assembly.
cyutievm MyApp.dll -o protected/MyApp.dll
cp MyApp.runtimeconfig.json protected/
dotnet protected/MyApp.dll
```

`dotnet build -c Release` followed by `dotnet CyutieVM/bin/Release/net10.0/CyutieVM.dll` runs it without installing.

Only the assembly is written. Copy `runtimeconfig.json` and any dependencies next to it yourself. `--nonce` makes a
build reproducible. `--config` reads the options from a TOML file. [Using CyutieVM](docs/usage.md) covers the options,
the config file, the build report and the library API.

## Documentation

| Page | What it covers |
|---|---|
| [Overview](docs/overview.md) | The architecture on one page, the words the other pages use and where each part lives. |
| [Using CyutieVM](docs/usage.md) | The command line, the config file, the API and the build report. |
| [Protecting Calc one layer at a time](docs/walkthrough.md) | One six-instruction method protected a layer at a time. Shows what a decompiler makes of each build. |
| [CIL to IR](docs/cil-to-ir.md) | How a module is normalised and each method is lifted into an e-graph and hardened. |
| [The engine compiler](docs/engine-compiler.md) | The two backends and what they share. |
| [The generated engine](docs/generated-engine.md) | The default backend: requirements, forms and how an engine is written as IL. |
| [The bench engine](docs/bench-engine.md) | The second backend: an instruction set, register allocation, an encrypted blob and a written runtime. |
| [How fast and how safe each form is](docs/forms.md) | The speed and the security of every form in one table. |
| [Instruction sets and fusion](docs/instruction-sets.md) | Which paths have an instruction set, how each is encoded and how frequent runs are fused. |
| [Protections](docs/protections.md) | The protection plan, depth, password guarded code, anti-debug, integrity and the watermark. |
| [Limitations](docs/limitations.md) | What is not supported and what behaves differently after protection. |

## Supported targets

The protector runs on .NET 10 or 11 and accepts assemblies that target .NET 8, 9, 10 or 11. It runs on .NET 10 where
that is installed and on .NET 11 otherwise. If both are installed, `dotnet --roll-forward LatestMajor CyutieVM.dll` runs
it on 11. The output is the same byte for byte on either. .NET Framework, .NET Standard and anything older than .NET 8
are refused. Their framework assemblies cannot be resolved against the runtime the protector runs on.

A protected program runs where its .NET runs. One built with [`--strict-binding`](docs/protections.md#strict-binding)
runs on x64 Linux or x64 Windows only. The tests run on x64 Linux. The same programs gave the same results with
Microsoft's Windows runtime under Wine. Nothing has been tested on Windows itself, on macOS or on another processor yet.

## What works

This version is built and tested for whole console programs that target .NET 8 or later. The build refuses anything it
cannot translate and says why. Most gaps show up when you protect the program and not when a user runs it.

As a check, 717 small public programs were protected and run beside their originals. Most are from Rosetta Code. 33 were
refused and 39 long computations had not finished after five minutes. Of the other 645, all but one printed what the
original did. That one prints its own class names. About 65 print random numbers, times or thread order and only part of
their output could be compared.

These work and are covered by the regression programs:

- classes, inheritance, interfaces, structs, records, generics, closures, iterators, events and pattern matching
- exceptions, filters and `finally`
- `async` and `await`, tasks, channels, `Parallel.For`, locks and cancellation
- the framework's collections and most of LINQ over framework types and the program's own types
- strings, formatting, spans, dates, files, streams, processes, sockets, `HttpClient` and cryptography
- `JsonNode`, `JsonDocument`, XLinq and JSON serialization of framework types
- dependency injection where services are registered with factories

These are not ready:

- ASP.NET. A minimal API program is refused.
- class libraries. Only [a small part](docs/limitations.md#libraries) of them works and the build refuses the rest.
- desktop applications. They have had far less testing.
- anything built on reflection over the program's own types: `JsonSerializer` over a class or record, `dynamic` and
  dependency injection by type (`AddSingleton<IClock, Clock>()`)
- programs that spend their time in tight loops. See [what it costs](#what-it-costs).

## Limitations

Obfuscation makes a program harder to read. Anyone who can run it can eventually work out what it does.

- Calls into the .NET framework are visible. An analyst can see which framework methods your program calls.
- A method the compiler cannot translate stays as ordinary .NET code under a new name. The build report lists each one
  with the reason. `Main` is the exception: if it cannot be translated, nothing is written.
- The engine is ordinary IL. A .NET emulator can run a protected program without the anti-debug checks noticing.
- Native code in the process or a changed copy of .NET can read every method as it is compiled. The anti-debug checks
  find the usual ways in. They do not find somebody who hides them.
- Protected programs are bigger and slower. `Calc` went from 4.6 KB and 47 ms to 572 KB and 150 ms in a default build.
  With one level of depth it is 9.3 MB and 0.8 seconds.
- Stack traces show the engine's methods and not yours.
- Classes are renamed. Code that prints a type's name prints the new one.
- Unsafe code and arrays of three or more dimensions are not supported. Neither are serializing your own classes and
  some of LINQ over your own types.

[Limitations](docs/limitations.md) has the full list, including the smaller differences in how arrays and spans behave.

## Licence

CyutieVM is licensed under the [AGPL-3.0](LICENSE). Read this before using it on anything you distribute. A protected
assembly contains an engine that CyutieVM wrote and code copied from CyutieVM's own runtime. That makes it a derivative
work. If you distribute one you must offer its source under the AGPL as well. In practice that limits it to open source
projects, research and learning how this kind of protection works.

The packages in `deps/echo` are Washi's Echo, built from a fork and licensed under the LGPL-3.0. Their source and the
changes are described in [deps/echo/README.md](deps/echo/README.md). AsmResolver is MIT licensed.

## Building and contributing

```
dotnet build
dotnet test
```

Warnings are errors. The tests cover the parts that could be wrong without anything failing, such as the key
schedule, the loop analyses and the anti-debug readers. A change to the compiler is checked by protecting a real program
and comparing its output with the original's. See
[CONTRIBUTING.md](CONTRIBUTING.md) before opening a pull request.
