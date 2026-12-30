# Changelog

## 0.1.0-preview.1

The first preview.

- Protects whole .NET 8, 9, 10 and 11 console programs. Every method is compiled for a virtual machine generated for
  that build and removed from the assembly.
- Refuses a program it cannot translate. It says what it could not handle and writes nothing.
- Can write metadata that .NET runs and analysis tools fail to read (`--parser-tricks`).
- Installs as the .NET tool `cyutievm`. `CyutieVM.Core` is the library.

The README lists [what works](README.md#what-works) and the [limitations](docs/limitations.md). Options, the config
file and the library API may change before 1.0. The same input, mark and nonce give the same assembly only with the same
version of the tool.
