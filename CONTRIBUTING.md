# Contributing

Bug reports and pull requests are welcome. Contributions are accepted under the AGPL-3.0, the same licence as the rest
of the project.

## Reporting bugs

The most serious bug is a protected program that behaves differently from the original. Please include:

- the input assembly or a small program that shows the problem
- the exact command line
- the `--nonce` value from the build report

## Building and testing

You need the .NET 10 SDK.

```
dotnet build
dotnet test
```

The tests only run a few small protected methods. If you change the compiler or the runtime, also protect a small
program and check that it prints the same output as the original.

## Finding your way around

The [overview](docs/overview.md) explains how the compiler is put together. Where a change goes depends on what it does:

| The change affects | Where it goes |
|---|---|
| what a method computes | the IR, in `EGraph` and `Protection` |
| how one engine stores or runs a program | that engine, in `Generate` or `Select` |
| names, member order or which types exist | a shaping pass, in `Compile/Shaping` |

These folders are in `CyutieVM.Core`. A protection added to the IR works with both engines.

## Code style

- Use file-scoped namespaces, four spaces and braces on their own line.
- Put one public type in each file and name the file after it.
- Seal classes that nothing inherits from.
- Do not use primary constructors.
- Public members of public types check their arguments with
  `if (x is null) throw new ArgumentNullException(nameof(x));`. Internal code relies on nullable annotations.
- Write XML documentation for public members of public types.
- Fix warnings instead of suppressing them. The build treats them as errors.
- Write a comment only where the code cannot say it. Put the history of a change in its commit message.
