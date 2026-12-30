using CyutieVM.Core.Vm;

namespace CyutieVM.Core.Generate.Emit.Keys;

/// <summary>Names what <see cref="RuntimeWatch" /> looks for.</summary>
internal enum ProcessWatch
{
    Opened,
    Started,
    Attached,
    Loaded,
    Mapped,
    Compiler,
    Breakpoints
}
